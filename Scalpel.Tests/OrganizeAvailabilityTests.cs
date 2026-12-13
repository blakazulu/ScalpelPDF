using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

/// <summary>
/// Organize pages panel (Task Home stage 2, Task 5): which page actions the current selection
/// allows. Review focus 3: nothing selected, everything selected, first page, last page.
/// </summary>
public class OrganizeAvailabilityTests
{
    [Fact]
    public void NoSelection_DisablesAllSelectionActions()
    {
        var a = OrganizeAvailability.For(5, []);

        Assert.False(a.Earlier);
        Assert.False(a.Later);
        Assert.False(a.Rotate);
        Assert.False(a.Delete);
        Assert.False(a.Extract);
        Assert.Equal(OrganizeAvailability.NoSelectionKey, a.DeleteBlockedKey);
        Assert.Equal(OrganizeAvailability.NoSelectionKey, OrganizeAvailability.BlockedKey("earlier", 5, []));
        Assert.Equal(OrganizeAvailability.NoSelectionKey, OrganizeAvailability.BlockedKey("extract", 5, []));
    }

    [Fact]
    public void AllPagesSelected_DisablesDeleteWithKey()
    {
        var a = OrganizeAvailability.For(3, [0, 1, 2]);

        Assert.False(a.Delete);
        Assert.Equal("Str_Org_DeleteAll_Blocked", a.DeleteBlockedKey);
        Assert.Equal("Str_Org_DeleteAll_Blocked", OrganizeAvailability.BlockedKey("delete", 3, [0, 1, 2]));
        // Everything else still works on the whole document.
        Assert.True(a.Rotate);
        Assert.True(a.Extract);
        Assert.False(a.Earlier);   // page 1 is in the selection
        Assert.False(a.Later);     // the last page is in the selection
    }

    [Fact]
    public void FirstPageSelected_DisablesEarlier()
    {
        var a = OrganizeAvailability.For(4, [0]);

        Assert.False(a.Earlier);
        Assert.True(a.Later);
        Assert.True(a.Delete);
        Assert.Null(a.DeleteBlockedKey);
        Assert.Equal(OrganizeAvailability.FirstPageKey, OrganizeAvailability.BlockedKey("earlier", 4, [0]));
        Assert.Null(OrganizeAvailability.BlockedKey("later", 4, [0]));
    }

    [Fact]
    public void LastPageSelected_DisablesLater()
    {
        var a = OrganizeAvailability.For(4, [3]);

        Assert.True(a.Earlier);
        Assert.False(a.Later);
        Assert.Equal(OrganizeAvailability.LastPageKey, OrganizeAvailability.BlockedKey("later", 4, [3]));
    }

    [Fact]
    public void NonContiguous_EnablesBoth()
    {
        var a = OrganizeAvailability.For(6, [1, 3, 4]);

        Assert.True(a.Earlier);
        Assert.True(a.Later);
        Assert.True(a.Rotate);
        Assert.True(a.Delete);
        Assert.True(a.Extract);
        Assert.Null(a.DeleteBlockedKey);
    }

    [Fact]
    public void SinglePageDocument_CannotMoveOrDelete()
    {
        var a = OrganizeAvailability.For(1, [0]);

        Assert.False(a.Earlier);
        Assert.False(a.Later);
        Assert.False(a.Delete);
        Assert.Equal("Str_Org_DeleteAll_Blocked", a.DeleteBlockedKey);
        Assert.True(a.Rotate);
    }

    [Fact]
    public void Normalize_DropsDuplicatesAndOutOfRangeAndSorts()
    {
        Assert.Equal([0, 2, 4], OrganizeAvailability.Normalize(5, [4, 2, 2, -1, 0, 7]));
        // Stale indices only (a reload shrank the document): nothing is selected.
        var a = OrganizeAvailability.For(2, [5, 6]);
        Assert.False(a.Rotate);
        Assert.Equal(OrganizeAvailability.NoSelectionKey, a.DeleteBlockedKey);
    }

    [Theory]
    [InlineData(new[] { 1 }, "2")]
    [InlineData(new[] { 1, 2 }, "2, 3")]
    [InlineData(new[] { 1, 2, 3 }, "2-4")]
    [InlineData(new[] { 6, 0, 1, 2, 4 }, "1-3, 5, 7")]
    public void PageListText_CompressesRunsOfThreeOrMore(int[] zeroBased, string expected)
    {
        Assert.Equal(expected, OrganizeAvailability.PageListText(zeroBased));
    }

    [Fact]
    public void InsertAfter_IsTheLastSelectedPageElseTheLastPage()
    {
        Assert.Equal(3, OrganizeAvailability.InsertAfter(6, [1, 3]));
        Assert.Equal(5, OrganizeAvailability.InsertAfter(6, []));
    }

    [Fact]
    public void StepMap_MovesEachSelectedPageOnePlaceAndKeepsTheirOrder()
    {
        // Earlier: pages 2 and 3 (0-based) of 5 move up past page 1.
        Assert.Equal([0, 2, 3, 1, 4], OrganizeAvailability.StepMap(5, [2, 3], -1));
        // Later: non-contiguous pages 0 and 2 each move one place down.
        Assert.Equal([1, 0, 3, 2, 4], OrganizeAvailability.StepMap(5, [0, 2], +1));
        // A move that would leave the document is refused as a whole (identity).
        Assert.Equal([0, 1, 2], OrganizeAvailability.StepMap(3, [0, 1], -1));
        Assert.Equal([0, 1, 2], OrganizeAvailability.StepMap(3, [2], +1));
    }
}
