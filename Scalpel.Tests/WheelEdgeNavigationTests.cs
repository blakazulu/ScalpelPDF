using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

public sealed class WheelEdgeNavigationTests
{
    [Fact]
    public void Continuous_AlwaysScrollsContent()
    {
        Assert.False(WheelEdgeNavigation.IsAtEdge(continuous: true, offset: 500, scrollable: 500, delta: -120));
        Assert.False(WheelEdgeNavigation.IsAtEdge(continuous: true, offset: 0, scrollable: 0, delta: -120));
    }

    [Fact]
    public void PageFitsViewport_IsAlwaysAtEdge()
    {
        Assert.True(WheelEdgeNavigation.IsAtEdge(false, 0, 0, -120));
        Assert.True(WheelEdgeNavigation.IsAtEdge(false, 0, 0, 120));
    }

    [Fact]
    public void TallPage_MidScroll_ScrollsContent()
    {
        Assert.False(WheelEdgeNavigation.IsAtEdge(false, 300, 1000, -120));
        Assert.False(WheelEdgeNavigation.IsAtEdge(false, 300, 1000, 120));
    }

    [Fact]
    public void TallPage_AtBottomScrollingDown_IsAtEdge()
    {
        Assert.True(WheelEdgeNavigation.IsAtEdge(false, 1000, 1000, -120));
        Assert.True(WheelEdgeNavigation.IsAtEdge(false, 999.6, 1000, -120));
    }

    [Fact]
    public void TallPage_AtBottomScrollingUp_ScrollsContent()
    {
        Assert.False(WheelEdgeNavigation.IsAtEdge(false, 1000, 1000, 120));
    }

    [Fact]
    public void TallPage_AtTopScrollingUp_IsAtEdge()
    {
        Assert.True(WheelEdgeNavigation.IsAtEdge(false, 0, 1000, 120));
    }

    [Fact]
    public void TallPage_AtTopScrollingDown_ScrollsContent()
    {
        Assert.False(WheelEdgeNavigation.IsAtEdge(false, 0, 1000, -120));
    }

    [Fact]
    public void SteadyWheelPastTheBottom_FlipsOnceTheQuietPeriodHasPassed()
    {
        // The notch that reaches the bottom is a content scroll; a user who keeps rolling
        // must reach the next page without having to pause.
        var start = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        var gate = new WheelPageFlipGate();
        gate.NoteContentScroll(start);
        Assert.False(gate.TryConfirm(-120, start.AddMilliseconds(150)));
        Assert.True(gate.TryConfirm(-120, start.AddMilliseconds(300)));
    }
}
