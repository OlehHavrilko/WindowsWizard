using BareOS.Core;
using BareOS.Core.Engine;
using Xunit;
using static BareOS.Core.Tests.Rig;

namespace BareOS.Core.Tests;

/// <summary>OOBE-контекст (D-039): пользовательские цели HKCU переносятся в профиль по умолчанию HKDU.</summary>
public class OobeRedirectTests
{
    const string UserKey = @"HKCU\Software\Test";
    const string DefaultKey = @"HKDU\Software\Test";

    [Fact]
    public void ForDefaultUser_RewritesHkcuToHkdu()
    {
        var card = T("t", Dw("a", "A", 0, UserKey));
        var moved = TweakCatalog.ForDefaultUser(new[] { card });
        var r = Assert.Single(Assert.Single(moved).Actions).Registry!;
        Assert.Equal(DefaultKey, r.Path);
        Assert.Equal("A", r.Name);
        Assert.Equal(RegKind.DWord, r.Kind);
        Assert.Equal("0", r.Data);
    }

    [Fact]
    public void ForDefaultUser_KeepsHklmAndOtherActions()
    {
        var card = T("t",
            Dw("m", "M", 1, @"HKLM\SOFTWARE\Test"),
            Svc_("s", "svc", StartType.Disabled),
            Task_("k", @"\Microsoft\Windows\Test\Task", false),
            Appx_("x", "JunkApp"),
            Cleanup_("c", CleanupKind.Temp));
        var moved = TweakCatalog.ForDefaultUser(new[] { card });
        Assert.Equal(card.Actions.Select(a => a.Id), Assert.Single(moved).Actions.Select(a => a.Id));
        Assert.Equal(@"HKLM\SOFTWARE\Test", Assert.Single(moved).Actions[0].Registry!.Path);
        Assert.NotNull(Assert.Single(moved).Actions[1].Service);
        Assert.NotNull(Assert.Single(moved).Actions[2].Task);
        Assert.NotNull(Assert.Single(moved).Actions[3].Appx);
        Assert.NotNull(Assert.Single(moved).Actions[4].Cleanup);
    }

    [Fact]
    public void ForDefaultUser_Idempotent_AndEmpty()
    {
        var card = T("t", Dw("a", "A", 0, UserKey));
        var once = TweakCatalog.ForDefaultUser(new[] { card });
        var twice = TweakCatalog.ForDefaultUser(once);
        Assert.Equal(DefaultKey, Assert.Single(Assert.Single(twice).Actions).Registry!.Path);
        Assert.Empty(TweakCatalog.ForDefaultUser(Array.Empty<Tweak>()));
    }

    [Fact]
    public void ForDefaultUser_MixedCaseHkcu_Rewritten()
    {
        var card = T("t", Dw("a", "A", 0, @"hkcu\Software\Test"));
        var moved = TweakCatalog.ForDefaultUser(new[] { card });
        Assert.Equal(DefaultKey, Assert.Single(Assert.Single(moved).Actions).Registry!.Path);
    }

    [Fact]
    public void Engine_ApplyRevert_WithRedirectedCards_TouchesOnlyHkdu()
    {
        var r = new Rig();
        r.Reg.SetDword(UserKey, "A", 1);     // «профиль владельца» — его трогать нельзя
        r.Reg.SetDword(DefaultKey, "A", 9);  // исходное значение профиля по умолчанию
        var card = TweakCatalog.ForDefaultUser(new[] { T("t", Dw("a", "A", 0, UserKey)) });

        var rep = r.Engine.Apply(card);
        Assert.True(rep.Ok);
        Assert.Equal(D(0), r.Reg.Read(DefaultKey, "A"));
        Assert.Equal(D(1), r.Reg.Read(UserKey, "A"));   // HKCU не тронут

        var rev = r.NextRun("run2").Revert(card);
        Assert.True(rev.Ok);
        Assert.Equal(D(9), r.Reg.Read(DefaultKey, "A"));   // исходное HKDU восстановлено
        Assert.Equal(D(1), r.Reg.Read(UserKey, "A"));
    }

    [Fact]
    public void Engine_Verify_WithRedirectedCards_ChecksHkdu()
    {
        var r = new Rig();
        var card = TweakCatalog.ForDefaultUser(new[] { T("t", Dw("a", "A", 0, UserKey)) });
        r.Engine.Apply(card);
        var rep = r.NextRun("run2").Verify(card);
        Assert.True(rep.Ok);
        Assert.Equal(ActionStatus.Verified, Assert.Single(rep.Entries).Status);
    }
}