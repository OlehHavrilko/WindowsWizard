using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BareOS.Core.Windows;

/// <summary>Чтение инвариантов SAFETY §1 (F-07). Только чтение, ничего не меняет.
/// Каждый инвариант читается независимо: сбой одного даёт "unknown:", а не падение всей проверки.
/// Secure Boot, TPM и число драйверов требуют прав администратора; без них — unknown (приёмку блокирует).</summary>
public sealed class InvariantsProbe : IInvariantsProbe
{
    private readonly IRegistryAccess _registry;
    private readonly IServiceAccess _services;
    private readonly IFeatureAccess _features;

    public InvariantsProbe(IRegistryAccess registry, IServiceAccess services, IFeatureAccess features)
    {
        _registry = registry;
        _services = services;
        _features = features;
    }

    public IReadOnlyList<InvariantState> Read()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Инварианты читаются только в Windows.");
        var list = new List<InvariantState>
        {
            Reg("vbs", @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity"),
            Reg("hvci", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled"),
            Svc("svc:HvHost", "HvHost"),
            Svc("svc:LxssManager", "LxssManager"),
            Svc("svc:WinDefend", "WinDefend"),
            Svc("svc:wuauserv", "wuauserv"),
            Svc("svc:Docker", "com.docker.service"),
            Feature("feature:VirtualMachinePlatform", "VirtualMachinePlatform"),
        };
        list.AddRange(SecureBootAndTpm());
        list.AddRange(StoreAndXbox());
        list.Add(DriverCount());
        return list;
    }

    private InvariantState Reg(string id, string path, string name)
    {
        try
        {
            var v = _registry.Read(@"HKLM\" + path, name);
            return new InvariantState(id, v.Exists ? $"{v.Kind}:{v.Data}" : InvariantState.Absent);
        }
        catch (Exception ex) { return Unknown(id, ex); }
    }

    private InvariantState Svc(string id, string name)
    {
        try
        {
            var s = _services.Read(name);
            return new InvariantState(id, s.Exists ? s.Start.ToString() : InvariantState.Absent);
        }
        catch (Exception ex) { return Unknown(id, ex); }
    }

    private InvariantState Feature(string id, string name)
    {
        try
        {
            var f = _features.Read(name);
            return new InvariantState(id, f.Exists ? (f.Enabled ? "Enabled" : "Disabled") : InvariantState.Absent);
        }
        catch (Exception ex) { return Unknown(id, ex); }
    }

    /// <summary>Secure Boot и TPM одним вызовом PowerShell (Confirm-SecureBootUEFI и Get-Tpm требуют администратора).</summary>
    private static IEnumerable<InvariantState> SecureBootAndTpm()
    {
        const string script = """
            $sb = 'unknown'; try { $sb = (Confirm-SecureBootUEFI).ToString() } catch {}
            $tp = 'unknown'; try { $t = Get-Tpm; $tp = 'present=' + $t.TpmPresent + ';enabled=' + $t.TpmEnabled + ';version=' + $t.ManufacturerVersion } catch {}
            'secureboot=' + $sb
            'tpm=' + $tp
            """;
        string sb = InvariantState.UnknownPrefix + " Confirm-SecureBootUEFI недоступен (нужны права администратора и UEFI)";
        string tpm = InvariantState.UnknownPrefix + " Get-Tpm недоступен (нужны права администратора)";
        try
        {
            foreach (var line in Ps(script).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith("secureboot=", StringComparison.Ordinal))
                {
                    var v = line["secureboot=".Length..];
                    sb = v is "True" or "False" ? v : InvariantState.UnknownPrefix + " " + v;
                }
                else if (line.StartsWith("tpm=", StringComparison.Ordinal))
                {
                    var v = line["tpm=".Length..];
                    tpm = v.StartsWith("present=", StringComparison.Ordinal) ? v : InvariantState.UnknownPrefix + " " + v;
                }
            }
        }
        catch (Exception ex)
        {
            sb = InvariantState.UnknownPrefix + " " + ex.Message;
            tpm = InvariantState.UnknownPrefix + " " + ex.Message;
        }
        yield return new InvariantState("secureboot", sb);
        yield return new InvariantState("tpm", tpm);
    }

    /// <summary>Store и Xbox-стек одним вызовом PowerShell: присутствие пакетов для всех пользователей.</summary>
    private static IEnumerable<InvariantState> StoreAndXbox()
    {
        var names = new[] { "Microsoft.WindowsStore", "Microsoft.GamingApp", "Microsoft.XboxGamingOverlay" };
        const string script = """
            foreach ($n in 'Microsoft.WindowsStore','Microsoft.GamingApp','Microsoft.XboxGamingOverlay') {
              $c = (Get-AppxPackage -AllUsers -Name $n | Measure-Object).Count
              $n + '=' + $c
            }
            """;
        var found = new Dictionary<string, int>(StringComparer.Ordinal);
        Exception? error = null;
        try
        {
            foreach (var line in Ps(script).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var i = line.IndexOf('=');
                if (i > 0 && int.TryParse(line[(i + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var c))
                    found[line[..i]] = c;
            }
        }
        catch (Exception ex) { error = ex; }
        foreach (var n in names)
        {
            if (error is not null) yield return Unknown("appx:" + n, error);
            else if (found.TryGetValue(n, out var c)) yield return new InvariantState("appx:" + n, c > 0 ? "present" : InvariantState.Absent);
            else yield return Unknown("appx:" + n, new IOException("пакет не прочитан"));
        }
    }

    /// <summary>Число драйверов в Driver Store (pnputil): опубликованные имена oemNN.inf не зависят от языка системы.
    /// Сверяется количество (VERIFICATION §3.1); состав — ручной пункт приёмки.</summary>
    private static InvariantState DriverCount()
    {
        try
        {
            var psi = new ProcessStartInfo("pnputil.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("/enum-drivers");
            using var p = Process.Start(psi) ?? throw new InvalidOperationException("pnputil.exe не запущен");
            var output = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) return Unknown("drivers", new IOException($"pnputil /enum-drivers: код {p.ExitCode}"));
            var count = Regex.Matches(output, @"oem\d+\.inf", RegexOptions.IgnoreCase).Select(m => m.Value.ToLowerInvariant()).Distinct().Count();
            return new InvariantState("drivers", "count=" + count.ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception ex) { return Unknown("drivers", ex); }
    }

    private static InvariantState Unknown(string id, Exception ex) => new(id, InvariantState.UnknownPrefix + " " + ex.Message);

    private static string Ps(string script)
    {
        var psi = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive"); psi.ArgumentList.Add("-Command"); psi.ArgumentList.Add(script);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("powershell.exe не запущен");
        var o = p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit();
        return o;
    }
}