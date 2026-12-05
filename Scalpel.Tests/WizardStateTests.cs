using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class WizardStateTests
{
    private static WizardStep Step(string id, StepKind kind,
        Func<WizardState, bool>? canContinue = null, Func<WizardState, bool>? skip = null)
        => new WizardStep { Id = id, Kind = kind, TitleKey = "t_" + id, HintKey = "h_" + id, CanContinue = canContinue, Skip = skip };

    private static TaskDefinition Task(TaskId id, params WizardStep[] steps)
        => new TaskDefinition
        {
            Id = id, Group = RailGroup.BeforeSend, TitleKey = "t", ExplainerKey = "e", Icon = "i",
            NeedsDocument = true, Steps = steps,
        };

    [Fact]
    public void Next_SkipsStepsWhoseSkipIsTrue()
    {
        var def = Task(TaskId.Shrink,
            Step("choose", StepKind.Choose),
            Step("form", StepKind.Form, skip: s => s.Values.ContainsKey("simple")),
            Step("review", StepKind.Review));
        var st = new WizardState(def);
        st.Values["simple"] = "1";

        Assert.True(st.Next());
        Assert.Equal(2, st.StepIndex);
        Assert.Equal("review", st.Current!.Id);
    }

    [Fact]
    public void Next_RefusedWhenCanContinueFalse()
    {
        var def = Task(TaskId.Shrink,
            Step("choose", StepKind.Choose, canContinue: s => s.Values.ContainsKey("level")),
            Step("review", StepKind.Review));
        var st = new WizardState(def);

        Assert.False(st.CanContinue);
        Assert.False(st.Next());
        Assert.Equal(0, st.StepIndex);

        st.Values["level"] = "High";
        Assert.True(st.CanContinue);
        Assert.True(st.Next());
        Assert.Equal(1, st.StepIndex);
    }

    [Fact]
    public void Back_ReturnsOverSkippedSteps()
    {
        var def = Task(TaskId.Shrink,
            Step("choose", StepKind.Choose),
            Step("form", StepKind.Form, skip: _ => true),
            Step("review", StepKind.Review));
        var st = new WizardState(def);
        Assert.False(st.CanGoBack);

        Assert.True(st.Next());
        Assert.Equal(2, st.StepIndex);
        Assert.True(st.CanGoBack);
        Assert.True(st.Back());
        Assert.Equal(0, st.StepIndex);
        Assert.False(st.Back());
    }

    [Fact]
    public void Back_RefusedWhileRunningAndOnDone()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        Assert.True(st.Next());
        st.BeginRun();
        Assert.True(st.IsRunning);
        Assert.False(st.CanGoBack);
        Assert.False(st.Back());
        Assert.Equal(1, st.StepIndex);

        st.RunSucceeded();
        Assert.Equal(StepKind.Done, st.Current!.Kind);
        Assert.False(st.CanGoBack);
        Assert.False(st.Back());
        Assert.Equal(2, st.StepIndex);
    }

    [Fact]
    public void VisibleCounts_ExcludeSkippedRunAndDone()
    {
        var def = Task(TaskId.Shrink,
            Step("form", StepKind.Form, skip: _ => true),
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        Assert.Equal(1, st.VisibleStepCount);
    }

    [Fact]
    public void VisibleStepNumber_CountsPositionAmongVisibleSteps()
    {
        var def = Task(TaskId.Shrink,
            Step("a", StepKind.Choose),
            Step("b", StepKind.Form, skip: _ => true),
            Step("c", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        Assert.Equal(2, st.VisibleStepCount);
        Assert.Equal(1, st.VisibleStepNumber);
        st.Next();
        Assert.Equal("c", st.Current!.Id);
        Assert.Equal(2, st.VisibleStepNumber);
    }

    [Fact]
    public void RunFailed_ReturnsToReviewKeepingValues()
    {
        var def = Task(TaskId.Shrink,
            Step("choose", StepKind.Choose),
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Values["level"] = "High";
        st.Next();
        st.Next();
        Assert.Equal(StepKind.Run, st.Current!.Kind);
        st.BeginRun();

        st.RunFailed("boom");

        Assert.False(st.IsRunning);
        Assert.Equal("boom", st.Error);
        Assert.Equal(StepKind.Review, st.Current!.Kind);
        Assert.Equal("High", st.Values["level"]);

        Assert.True(st.Back());
        Assert.Null(st.Error);
    }

    [Fact]
    public void Next_ClearsError()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Next();
        st.BeginRun();
        st.RunFailed("boom");
        Assert.Equal("boom", st.Error);
        Assert.True(st.Next());
        Assert.Null(st.Error);
    }

    [Fact]
    public void RunSucceeded_LandsOnDone()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Next();
        st.BeginRun();
        st.RunSucceeded();

        Assert.False(st.IsRunning);
        Assert.Equal(2, st.StepIndex);
        Assert.Equal(StepKind.Done, st.Current!.Kind);
        Assert.Null(st.Error);
    }

    [Fact]
    public void BeginRun_RequiresRunStep()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        Assert.Throws<InvalidOperationException>(() => st.BeginRun());
    }

    [Fact]
    public void Reset_ReturnsToFirstStepAndClearsEverything()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Values["level"] = "High";
        st.Next();
        st.BeginRun();
        st.RunFailed("x");

        st.Reset();

        Assert.Equal(0, st.StepIndex);
        Assert.Empty(st.Values);
        Assert.Null(st.Error);
        Assert.False(st.IsRunning);
    }

    [Fact]
    public void SessionState_ReturnsSameStatePerTask_AndIsIndependentPerSession()
    {
        var def = Task(TaskId.Shrink,
            Step("a", StepKind.Choose),
            Step("review", StepKind.Review));
        var s1 = new WizardSessionState();
        var s2 = new WizardSessionState();

        var a = s1.For(def);
        Assert.Same(a, s1.For(def));
        Assert.Same(def, a.Task);

        a.Next();
        Assert.Equal(1, s1.For(def).StepIndex);
        Assert.Equal(0, s2.For(def).StepIndex);
        Assert.NotSame(a, s2.For(def));

        s1.ActiveTask = TaskId.Shrink;
        s1.Clear();
        Assert.Null(s1.ActiveTask);
        Assert.Equal(0, s1.For(def).StepIndex);
    }

    [Fact]
    public void SessionState_For_AcceptsTaskWithNoSteps()
    {
        var def = Task(TaskId.Read);
        var session = new WizardSessionState();
        var st = session.For(def);

        Assert.Same(st, session.For(def));
        Assert.False(st.HasSteps);
        Assert.Null(st.Current);
        Assert.False(st.CanContinue);
        Assert.False(st.CanGoBack);
        Assert.False(st.Next());
        Assert.False(st.Back());
        st.BeginRun();
        st.RunSucceeded();
        st.RunFailed("x");
        Assert.Equal(0, st.VisibleStepCount);
        Assert.Equal(0, st.VisibleStepNumber);
        Assert.False(st.IsRunning);
    }

    [Fact]
    public void RunFailed_WithoutReview_GoesBackToNearestNonRunStep()
    {
        var def = Task(TaskId.Shrink,
            Step("form", StepKind.Form),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Next();
        st.BeginRun();

        st.RunFailed("boom");

        Assert.Equal("form", st.Current!.Id);
        Assert.False(st.IsRunning);
        Assert.Equal("boom", st.Error);
    }

    [Fact]
    public void RunFailed_GoesToNearestShownStep_PassingHiddenStepsAndDone()
    {
        // Ruling R17: a run after a branch goes back into the branch, not to an earlier Review.
        Func<WizardState, bool> plainPath = s => !s.Values.ContainsKey("branch");
        var def = Task(TaskId.FillSign,
            Step("review", StepKind.Review),
            Step("done", StepKind.Done, skip: s => !plainPath(s)),
            Step("options", StepKind.Form, skip: plainPath),
            Step("identity", StepKind.Form, skip: plainPath),
            Step("hidden", StepKind.Form, skip: _ => true),
            Step("run", StepKind.Run, skip: plainPath),
            Step("done2", StepKind.Done, skip: plainPath));
        var st = new WizardState(def);
        st.Values["branch"] = "1";
        Assert.True(st.Next());   // options (done is skipped)
        Assert.True(st.Next());   // identity
        Assert.True(st.Next());   // run (the hidden step is stepped over)
        Assert.Equal("run", st.Current!.Id);
        st.BeginRun();

        st.RunFailed("wrong password");

        Assert.Equal("identity", st.Current!.Id);
        Assert.Equal("wrong password", st.Error);
        Assert.Equal("1", st.Values["branch"]);
        Assert.True(st.Back());
        Assert.Equal("options", st.Current!.Id);
    }

    [Fact]
    public void RunSucceeded_WithoutDone_StaysOnRunNotRunning()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run));
        var st = new WizardState(def);
        st.Next();
        st.BeginRun();

        st.RunSucceeded();

        Assert.Equal("run", st.Current!.Id);
        Assert.False(st.IsRunning);
        Assert.Null(st.Error);
    }

    [Fact]
    public void SkipHiddenSteps_MovesOffASkippedCurrentStep()
    {
        var def = Task(TaskId.FillSign,
            Step("fields", StepKind.Custom, skip: s => s.Values.TryGetValue("n", out var n) && n == "0"),
            Step("sign", StepKind.Tool),
            Step("review", StepKind.Review));
        var st = new WizardState(def);
        Assert.False(st.SkipHiddenSteps());   // nothing hidden yet
        Assert.Equal("fields", st.Current!.Id);

        st.Values["n"] = "0";
        Assert.True(st.SkipHiddenSteps());
        Assert.Equal("sign", st.Current!.Id);
        Assert.False(st.CanGoBack);
        Assert.False(st.SkipHiddenSteps());   // already on a shown step
    }

    [Fact]
    public void SkipHiddenSteps_LeavesARunningStepAlone()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run, skip: s => s.Values.ContainsKey("x")),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Next();
        st.BeginRun();
        st.Values["x"] = "1";
        Assert.False(st.SkipHiddenSteps());
        Assert.Equal("run", st.Current!.Id);
    }

    [Fact]
    public void Next_RefusedOnRunStep()
    {
        var def = Task(TaskId.Shrink,
            Step("review", StepKind.Review),
            Step("run", StepKind.Run),
            Step("done", StepKind.Done));
        var st = new WizardState(def);
        st.Next();
        Assert.Equal(StepKind.Run, st.Current!.Kind);

        Assert.False(st.Next());
        Assert.Equal(1, st.StepIndex);
    }
}
