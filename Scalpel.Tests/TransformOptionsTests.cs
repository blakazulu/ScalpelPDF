using Scalpel.Services.Wizards;
using Xunit;

namespace Scalpel.Tests;

/// <summary>
/// Organize pages panel (Task 5): the Transform fields are parsed exactly as the old
/// "Transform pages" dialog (MainWindow.ToolsTransform_Click) parsed them.
/// </summary>
public class TransformOptionsTests
{
    [Fact]
    public void TransformOptions_FromFields_ParsesTurnsAndClamps()
    {
        // The dialog's literal options and the panel's option keys give the same turns.
        Assert.Equal(0, TransformOptions.FromFields("0°", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(1, TransformOptions.FromFields("90° CW", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(2, TransformOptions.FromFields("180°", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(3, TransformOptions.FromFields("270° CW", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(1, TransformOptions.FromFields("Str_Tf_Rot90", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(2, TransformOptions.FromFields("Str_Tf_Rot180", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(3, TransformOptions.FromFields("Str_Tf_Rot270", "0", "100", false, false, true, "").QuarterTurns);
        Assert.Equal(0, TransformOptions.FromFields("nonsense", "0", "100", false, false, true, "").QuarterTurns);

        // Scale: clamped to 10..400 %, unparseable falls back to 100.
        Assert.Equal(10, TransformOptions.FromFields("0°", "0", "0", false, false, true, "").ScalePercent);
        Assert.Equal(400, TransformOptions.FromFields("0°", "0", "1000", false, false, true, "").ScalePercent);
        Assert.Equal(100, TransformOptions.FromFields("0°", "0", "abc", false, false, true, "").ScalePercent);
        Assert.Equal(100, TransformOptions.FromFields("0°", "0", "", false, false, true, "").ScalePercent);

        // Fine angle: clamped to -45..45, unparseable falls back to 0; negatives are allowed.
        Assert.Equal(45, TransformOptions.FromFields("0°", "90", "100", false, false, true, "").FineAngle);
        Assert.Equal(-45, TransformOptions.FromFields("0°", "-90", "100", false, false, true, "").FineAngle);
        Assert.Equal(-3, TransformOptions.FromFields("0°", "-3", "100", false, false, true, "").FineAngle);
        Assert.Equal(0, TransformOptions.FromFields("0°", "x", "100", false, false, true, "").FineAngle);

        // Flags and the range string pass through.
        var o = TransformOptions.FromFields("0°", "0", "100", true, true, false, " 2-5 ");
        Assert.True(o.FlipH);
        Assert.True(o.FlipV);
        Assert.False(o.ResizePage);
        Assert.Equal(" 2-5 ", o.Range);
    }

    [Fact]
    public void IsNoOp_OnlyWhenNothingWouldChange()
    {
        Assert.True(TransformOptions.FromFields("0°", "0", "100", false, false, true, "3").IsNoOp);
        Assert.True(TransformOptions.FromFields("0°", "0", "100", false, false, false, "").IsNoOp);   // resize alone does nothing
        Assert.False(TransformOptions.FromFields("90° CW", "0", "100", false, false, true, "").IsNoOp);
        Assert.False(TransformOptions.FromFields("0°", "2", "100", false, false, true, "").IsNoOp);
        Assert.False(TransformOptions.FromFields("0°", "0", "50", false, false, true, "").IsNoOp);
        Assert.False(TransformOptions.FromFields("0°", "0", "100", true, false, true, "").IsNoOp);
        Assert.False(TransformOptions.FromFields("0°", "0", "100", false, true, true, "").IsNoOp);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("   ", null, null)]
    [InlineData("2-5", 2, 5)]
    [InlineData("3", 3, null)]
    [InlineData("4:", 4, null)]
    [InlineData("-7", null, 7)]
    [InlineData("0-2", null, 2)]
    [InlineData("a-b", null, null)]
    public void ParseRange_MatchesTheDialog(string range, int? from, int? to)
    {
        Assert.Equal((from, to), TransformOptions.ParseRange(range));
    }

    [Fact]
    public void ToService_CarriesEveryValue()
    {
        var s = TransformOptions.FromFields("Str_Tf_Rot270", "-4", "250", true, false, false, "2-3").ToService();
        Assert.Equal(3, s.QuarterTurns);
        Assert.Equal(-4.0, s.FineAngleDegrees);
        Assert.Equal(2.5, s.Scale, 6);
        Assert.True(s.FlipHorizontal);
        Assert.False(s.FlipVertical);
        Assert.False(s.ResizePage);
        Assert.Equal(2, s.FromPage);
        Assert.Equal(3, s.ToPage);
    }
}
