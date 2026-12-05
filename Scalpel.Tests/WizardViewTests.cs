using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

public class WizardViewTests
{
    private static WizardStep Step(string id, StepKind kind,
        Func<WizardState, bool>? canContinue = null, Func<WizardState, bool>? skip = null,
        string? primary = null, IReadOnlyList<ToolField>? fields = null)
        => new WizardStep
        {
            Id = id, Kind = kind, TitleKey = "t_" + id, HintKey = "h_" + id,
            CanContinue = canContinue, Skip = skip, PrimaryKey = primary, Fields = fields ?? [],
        };

    private static TaskDefinition Task(params WizardStep[] steps) => new()
    {
        Id = TaskId.Shrink, Group = RailGroup.BeforeSend, TitleKey = "t", ExplainerKey = "e", Icon = "i",
        NeedsDocument = true, Steps = steps,
    };

    // choose -> (skipped form) -> review -> run -> done
    private static WizardState Flow(bool skipForm = true) => new(Task(
        Step("choose", StepKind.Choose, canContinue: s => s.Values.ContainsKey("choose")),
        Step("form", StepKind.Form, skip: _ => skipForm),
        Step("review", StepKind.Review, primary: "Str_Shrink_Run"),
        Step("run", StepKind.Run),
        Step("done", StepKind.Done)));

    [Fact]
    public void ListedSteps_LeaveOutSkippedRunAndDone()
    {
        Assert.Equal(new[] { 0, 2 }, WizardView.ListedSteps(Flow()));
        Assert.Equal(new[] { 0, 1, 2 }, WizardView.ListedSteps(Flow(skipForm: false)));
    }

    [Fact]
    public void RowMark_DoneCurrentUpcoming()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        st.Next();   // review
        Assert.Equal(StepRowMark.Done, WizardView.RowMark(st, 0));
        Assert.Equal(StepRowMark.Current, WizardView.RowMark(st, 2));
        Assert.Equal(StepRowMark.Upcoming, WizardView.RowMark(st, 3));
    }

    [Fact]
    public void Primary_FollowsCanContinue_AndUsesNextByDefault()
    {
        var st = Flow();
        Assert.Equal("Str_Wiz_Next", WizardView.PrimaryKey(st));
        Assert.False(WizardView.PrimaryEnabled(st));
        Assert.Equal(PrimaryOutcome.None, WizardView.Primary(st));

        st.Values["choose"] = "a";
        Assert.True(WizardView.PrimaryEnabled(st));
        Assert.Equal(PrimaryOutcome.Moved, WizardView.Primary(st));
        Assert.Equal("review", st.Current!.Id);
        Assert.Equal("Str_Shrink_Run", WizardView.PrimaryKey(st));
    }

    [Fact]
    public void Primary_LandingOnRun_StartsTheRun()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        WizardView.Primary(st);
        Assert.Equal(PrimaryOutcome.StartRun, WizardView.Primary(st));
        Assert.Equal(StepKind.Run, st.Current!.Kind);
        Assert.False(WizardView.ShowsCounter(st));
    }

    [Fact]
    public void Running_ShowsCancelAndWorking_PrimaryDisabled()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        WizardView.Primary(st);
        WizardView.Primary(st);
        st.BeginRun();
        Assert.True(WizardView.ShowsCancel(st));
        Assert.False(WizardView.ShowsBack(st));
        Assert.Equal("Str_Wiz_Working", WizardView.PrimaryKey(st));
        Assert.False(WizardView.PrimaryEnabled(st));
        Assert.Equal(PrimaryOutcome.None, WizardView.Primary(st));
    }

    [Fact]
    public void CompleteRun_SuccessGoesToDone_ThenPrimaryRestarts()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        WizardView.Primary(st);
        WizardView.Primary(st);
        st.BeginRun();
        WizardView.CompleteRun(st, null, cancelled: false);
        Assert.Equal("done", st.Current!.Id);
        Assert.Equal("Str_Wiz_Done", WizardView.PrimaryKey(st));
        Assert.True(WizardView.PrimaryEnabled(st));
        Assert.False(WizardView.ShowsBack(st));

        Assert.Equal(PrimaryOutcome.Restart, WizardView.Primary(st));
        Assert.Equal(0, st.StepIndex);
        Assert.Empty(st.Values);
    }

    [Fact]
    public void CompleteRun_ErrorGoesBackToReviewWithTheError()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        WizardView.Primary(st);
        WizardView.Primary(st);
        st.BeginRun();
        WizardView.CompleteRun(st, "disk full", cancelled: false);
        Assert.Equal("review", st.Current!.Id);
        Assert.Equal("disk full", st.Error);
        Assert.Equal("a", st.Values["choose"]);
    }

    [Fact]
    public void CompleteRun_CancelGoesBackToReviewWithNoErrorText()
    {
        var st = Flow();
        st.Values["choose"] = "a";
        WizardView.Primary(st);
        WizardView.Primary(st);
        st.BeginRun();
        WizardView.CompleteRun(st, "ignored", cancelled: true);
        Assert.Equal("review", st.Current!.Id);
        Assert.Equal("", st.Error);
        Assert.False(st.IsRunning);
    }

    [Fact]
    public void CompleteRun_IgnoredWhenNotRunning()
    {
        var st = Flow();
        WizardView.CompleteRun(st, null, cancelled: false);
        Assert.Equal(0, st.StepIndex);
    }

    [Fact]
    public void FinishedRunWithoutDone_PrimaryIsDoneAndRestarts()
    {
        var st = new WizardState(Task(Step("review", StepKind.Review), Step("run", StepKind.Run)));
        Assert.Equal(PrimaryOutcome.StartRun, WizardView.Primary(st));
        st.BeginRun();
        WizardView.CompleteRun(st, null, cancelled: false);
        Assert.True(WizardView.IsFinishedRun(st));
        Assert.Equal("Str_Wiz_Done", WizardView.PrimaryKey(st));
        Assert.True(WizardView.PrimaryEnabled(st));
        Assert.Equal(PrimaryOutcome.Restart, WizardView.Primary(st));
        Assert.Equal("review", st.Current!.Id);
    }

    [Fact]
    public void FormValues_DefaultFromField_ThenReadBackWhatWasWritten()
    {
        var text = new ToolField("Str_Fld_Reason", ToolFieldKind.Text, value: "Approved");
        var check = new ToolField("Str_Fld_Ltv", ToolFieldKind.Check, isChecked: true);
        var st = Flow(skipForm: false);

        Assert.Equal("Approved", WizardView.ReadText(st, text));
        Assert.True(WizardView.ReadChecked(st, check));

        WizardView.WriteText(st, text, "Signed");
        WizardView.WriteChecked(st, check, false);
        Assert.Equal("Signed", st.Values["Str_Fld_Reason"]);
        Assert.Equal("0", st.Values["Str_Fld_Ltv"]);
        Assert.Equal("Signed", WizardView.ReadText(st, text));
        Assert.False(WizardView.ReadChecked(st, check));
    }

    [Fact]
    public void ChosenId_IsStoredUnderTheStepId()
    {
        var st = Flow();
        var choose = st.Current!;
        Assert.Null(WizardView.ChosenId(st, choose));
        st.Values["choose"] = "small";
        Assert.Equal("small", WizardView.ChosenId(st, choose));
    }

    [Fact]
    public void NoSteps_EverythingIsInert()
    {
        var st = new WizardState(Task());
        Assert.Empty(WizardView.ListedSteps(st));
        Assert.False(WizardView.ShowsCounter(st));
        Assert.False(WizardView.PrimaryEnabled(st));
        Assert.Equal(PrimaryOutcome.None, WizardView.Primary(st));
    }
}
