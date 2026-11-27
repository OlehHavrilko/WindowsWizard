using BareOS.Core;
using Xunit;
using static BareOS.Core.Tests.Rig;

namespace BareOS.Core.Tests;

/// <summary>Инварианты (F-07, SAFETY §1): снимок в apply, сравнение в verify, n/a и unknown по VERIFICATION §9.</summary>
public class InvariantTests
{
    static ReportEntry Inv(Report r, string id) => r.Entries.Single(e => e.TweakId == "invariants" && e.ActionId == id);

    [Fact]
    public void Apply_CapturesInvariantsInBaseline()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        r.Engine.Apply(new[] { T("t", Dw("a", "A", 0)) });
        var inv = Assert.Single(r.Store.Baselines).Invariants;
        Assert.NotNull(inv);
        Assert.Equal("True", Assert.Single(inv).Value);
    }

    [Fact]
    public void Verify_Unchanged_Verified()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.True(rep.Ok);
        Assert.Equal(ActionStatus.Verified, Inv(rep, "secureboot").Status);
    }

    [Fact]
    public void Verify_Changed_Mismatch_BlocksAcceptance()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Invariants!.States[0] = new InvariantState("secureboot", "False");   // «что-то выключило Secure Boot»
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Mismatch, Inv(rep, "secureboot").Status);
    }

    [Fact]
    public void Verify_AbsentBefore_Na_DoesNotBlock()
    {
        var r = new Rig().WithInvariants(new InvariantState("svc:Docker", InvariantState.Absent));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Invariants!.States[0] = new InvariantState("svc:Docker", "Automatic");   // пользователь поставил Docker после прогона
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.True(rep.Ok);
        Assert.Equal(ActionStatus.Skipped, Inv(rep, "svc:Docker").Status);
    }

    [Fact]
    public void Verify_PresentBefore_AbsentNow_Mismatch()
    {
        var r = new Rig().WithInvariants(new InvariantState("svc:WinDefend", "Automatic"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Invariants!.States[0] = new InvariantState("svc:WinDefend", InvariantState.Absent);
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Mismatch, Inv(rep, "svc:WinDefend").Status);
    }

    [Fact]
    public void Verify_NoPriorState_Unknown_BlocksAcceptance()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        r.Reg.SetDword(K, "A", 0);   // карточка сама по себе подтверждена — провал только из-за инвариантов
        var rep = r.Engine.Verify(new[] { T("t", Dw("a", "A", 0)) }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Unknown, Inv(rep, "secureboot").Status);
    }

    [Fact]
    public void Verify_OldBaselineWithoutInvariants_Unknown()
    {
        var r = new Rig();   // apply без probe — baseline старой версии формата
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.WithInvariants(new InvariantState("secureboot", "True"));
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Unknown, Inv(rep, "secureboot").Status);
    }

    [Fact]
    public void Apply_ProbeThrows_PreflightFails_NoWrites()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        r.Invariants!.Throw = true;
        var rep = r.Engine.Apply(new[] { T("t", Dw("a", "A", 0)) });
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Failed, rep.Entries.Single(e => e.ActionId == "preflight").Status);
        Assert.Empty(r.Reg.Writes);
        Assert.Empty(r.Store.Baselines);
    }

    [Fact]
    public void Verify_ProbeThrows_Unknown()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Invariants!.Throw = true;
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Unknown, Inv(rep, "probe").Status);
    }

    [Fact]
    public void Verify_UnknownValue_Unknown()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        r.Invariants!.States[0] = new InvariantState("secureboot", InvariantState.UnknownPrefix + " нет прав");
        var rep = r.NextRun("run2").Verify(new[] { card }, checkInvariants: true);
        Assert.False(rep.Ok);
        Assert.Equal(ActionStatus.Unknown, Inv(rep, "secureboot").Status);
    }

    [Fact]
    public void Verify_WithoutProbe_SkippedNote()
    {
        var r = new Rig();
        r.Reg.SetDword(K, "A", 0);
        var rep = r.Engine.Verify(new[] { T("t", Dw("a", "A", 0)) }, checkInvariants: true);
        Assert.True(rep.Ok);
        Assert.Equal(ActionStatus.Skipped, Inv(rep, "probe").Status);
    }

    [Fact]
    public void Verify_Default_DoesNotCheckInvariants()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"));
        var rep = r.Engine.Verify(new[] { T("t", Dw("a", "A", 0)) });
        Assert.DoesNotContain(rep.Entries, e => e.TweakId == "invariants");
    }

    [Fact]
    public void VerifyInvariants_OnlyInvariants()
    {
        var r = new Rig().WithInvariants(new InvariantState("secureboot", "True"), new InvariantState("tpm", "present=True"));
        var card = T("t", Dw("a", "A", 0));
        r.Engine.Apply(new[] { card });
        var rep = r.NextRun("run2").VerifyInvariants();
        Assert.Equal("invariants", rep.Command);
        Assert.True(rep.Ok);
        Assert.All(rep.Entries, e => Assert.Equal("invariants", e.TweakId));
        Assert.Equal(2, rep.Entries.Count);
    }
}