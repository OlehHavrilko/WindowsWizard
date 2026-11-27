using BareOS.Core;
using Xunit;
using static BareOS.Core.Tests.Rig;

namespace BareOS.Core.Tests;

/// <summary>Drift Guard (F-05): сверка с манифестом последнего apply, переприменение только возвращённого.</summary>
public class DriftTests
{
    [Fact]
    public void Drift_NoApply_NotApplicable()
    {
        var r = new Rig();
        var d = r.Engine.Drift(new[] { T("t", Dw("a", "A", 0)) });
        Assert.True(d.Ok);
        Assert.Equal("", d.SourceRunId);
        Assert.Equal(DriftStatus.NotApplicable, Assert.Single(d.Entries).Status);
    }

    [Fact]
    public void Drift_AppliedUnchanged_Ok()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        var d = r.NextRun("run2").Drift(new[] { card });
        Assert.True(d.Ok);
        Assert.Equal("run1", d.SourceRunId);
        var e = Assert.Single(d.Entries);
        Assert.Equal(DriftStatus.Ok, e.Status);
        Assert.Equal("t", e.TweakId);
    }

    [Fact]
    public void Drift_SystemRestoredValue_Drifted()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Reg.SetDword(K, "A", 1);   // «Windows вернула значение после обновления»
        var d = r.NextRun("run2").Drift(new[] { card });
        Assert.False(d.Ok);
        Assert.Equal(DriftStatus.Drifted, Assert.Single(d.Entries).Status);
        Assert.Equal(new[] { "t" }, d.DriftedTweakIds);
    }

    [Fact]
    public void Drift_RevertAfterApply_NotApplicable()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.NextRun("run2").Revert(new[] { card });
        var d = r.NextRun("run3").Drift(new[] { card });
        Assert.True(d.Ok);
        var e = Assert.Single(d.Entries);
        Assert.Equal(DriftStatus.NotApplicable, e.Status);
        Assert.Contains("run2", e.Note);
    }

    [Fact]
    public void Drift_RemovedCard_Unknown()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        r.Engine.Apply(new[] { T("t", Dw("a", "A", 0)) });
        var d = r.NextRun("run2").Drift(Array.Empty<Tweak>());
        Assert.False(d.Ok);
        Assert.Equal(DriftStatus.Unknown, Assert.Single(d.Entries).Status);
    }

    [Fact]
    public void Drift_AppxReinstalled_Drifted()
    {
        var r = new Rig();
        r.Appx.Installed.Add("JunkApp_1.0.0.0_x64__abc");
        var card = T("appx.junk", Appx_("a", "JunkApp"));
        r.Engine.Apply(new[] { card });
        Assert.Empty(r.Appx.Installed);
        r.Appx.Installed.Add("JunkApp_1.0.0.0_x64__abc");   // обновление вернуло пакет
        var d = r.NextRun("run2").Drift(new[] { card });
        Assert.False(d.Ok);
        Assert.Equal(DriftStatus.Drifted, Assert.Single(d.Entries).Status);
    }

    [Fact]
    public void Drift_Cleanup_NotApplicable()
    {
        var r = new Rig();
        var card = T("storage.cleanup", Cleanup_("a", CleanupKind.Temp));
        r.Engine.Apply(new[] { card });
        var d = r.NextRun("run2").Drift(new[] { card });
        Assert.True(d.Ok);
        Assert.Equal(DriftStatus.NotApplicable, Assert.Single(d.Entries).Status);
    }

    [Fact]
    public void Drift_SavesReportWithCommandDrift()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.NextRun("run2").Drift(new[] { card });
        var saved = r.Store.Reports.Single(x => x.Command == "drift");
        Assert.Equal("run2", saved.RunId);
        Assert.True(saved.Ok);
    }

    [Fact]
    public void Drift_DriftedReport_MapsToMismatch()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Reg.SetDword(K, "A", 1);
        r.NextRun("run2").Drift(new[] { card });
        var saved = r.Store.Reports.Single(x => x.Command == "drift");
        Assert.False(saved.Ok);
        Assert.Equal(ActionStatus.Mismatch, Assert.Single(saved.Entries).Status);
    }

    [Fact]
    public void Drift_Reapply_RestoresOnlyDrifted_AndKeepsOriginalBaseline()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 1);
        r.Reg.SetDword(K, "B", 5);
        var drifted = T("t.drifted", Dw("a", "A", 0));
        var intact = T("t.intact", Dw("b", "B", 0));
        r.Engine.Apply(new[] { drifted, intact });
        r.Reg.SetDword(K, "A", 1);   // система вернула только A

        var d = r.NextRun("run2").Drift(new[] { drifted, intact });
        Assert.Equal(new[] { "t.drifted" }, d.DriftedTweakIds);

        var ids = d.DriftedTweakIds.ToHashSet(StringComparer.Ordinal);
        var subset = new[] { drifted, intact }.Where(t => ids.Contains(t.Id)).ToList();
        var rep = r.NextRun("run3").Apply(subset);
        Assert.True(rep.Ok);
        Assert.Equal(D(0), r.Reg.Read(K, "A"));
        Assert.Single(rep.Entries);   // нетронутый твик не переприменялся

        // Откат после переприменения возвращает ИСХОДНОЕ (до первого apply), а не промежуточное.
        var rev = r.NextRun("run4").Revert(new[] { drifted, intact });
        Assert.True(rev.Ok);
        Assert.Equal(D(1), r.Reg.Read(K, "A"));
        Assert.Equal(D(5), r.Reg.Read(K, "B"));
    }

    [Fact]
    public void Drift_AlreadyAppliedEntries_AreChecked()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 0);
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });   // AlreadyApplied
        r.Reg.SetDword(K, "A", 7);
        var d = r.NextRun("run2").Drift(new[] { card });
        Assert.Equal(DriftStatus.Drifted, Assert.Single(d.Entries).Status);
    }
}