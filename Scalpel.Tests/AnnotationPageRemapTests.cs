using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

// Page delete / move / insert must carry each page's unsaved overlay annotations to the page's
// new index (and drop the annotations of deleted pages) instead of clearing everything.
public sealed class AnnotationPageRemapTests
{
    private static Dictionary<int, List<string>> Pages(params (int page, string[] items)[] entries)
    {
        var d = new Dictionary<int, List<string>>();
        foreach (var (page, items) in entries) d[page] = [.. items];
        return d;
    }

    [Fact]
    public void Delete_MiddlePage_ShiftsLaterPagesDown()
    {
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForDelete(3, [1]));
        Assert.Equal(2, result.Count);
        Assert.Equal(["a"], result[0]);
        Assert.Equal(["c"], result[1]);
    }

    [Fact]
    public void Delete_DropsDeletedPagesAnnotations()
    {
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForDelete(3, [0, 1]));
        Assert.Single(result);
        Assert.Equal(["c"], result[0]);
        Assert.DoesNotContain("b", result.Values.SelectMany(v => v));
    }

    [Fact]
    public void MultiDelete_NonContiguous()
    {
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]), (3, ["d"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForDelete(4, [0, 2]));
        Assert.Equal(2, result.Count);
        Assert.Equal(["b"], result[0]);
        Assert.Equal(["d"], result[1]);
    }

    [Fact]
    public void Delete_IgnoresDuplicateAndOutOfRangeIndexes()
    {
        var newToOld = AnnotationPageRemap.ForDelete(3, [1, 1, 9, -1]);
        Assert.Equal([0, 2], newToOld);
    }

    [Fact]
    public void Move_SwapsAnnotationsWithPage()
    {
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForMove(3, 0, 2));
        Assert.Equal(["b"], result[0]);
        Assert.Equal(["c"], result[1]);
        Assert.Equal(["a"], result[2]);
    }

    [Fact]
    public void Move_Backwards_ShiftsInBetweenPagesUp()
    {
        // Page 2 moved to the front: pages 0 and 1 become 1 and 2.
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForMove(3, 2, 0));
        Assert.Equal(["c"], result[0]);
        Assert.Equal(["a"], result[1]);
        Assert.Equal(["b"], result[2]);
    }

    [Fact]
    public void Move_AdjacentSwap()
    {
        Assert.Equal([1, 0, 2], AnnotationPageRemap.ForMove(3, 1, 0));
        Assert.Equal([0, 2, 1], AnnotationPageRemap.ForMove(3, 1, 2));
    }

    [Fact]
    public void Insert_AtZero_ShiftsAllUp()
    {
        var src = Pages((0, ["a"]), (1, ["b"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForInsert(2, 0));
        Assert.False(result.ContainsKey(0));
        Assert.Equal(["a"], result[1]);
        Assert.Equal(["b"], result[2]);
    }

    [Fact]
    public void Insert_InTheMiddle_KeepsEarlierPagesInPlace()
    {
        var src = Pages((0, ["a"]), (1, ["b"]), (2, ["c"]));
        var result = AnnotationPageRemap.Apply(src, AnnotationPageRemap.ForInsert(3, 2));
        Assert.Equal(["a"], result[0]);
        Assert.Equal(["b"], result[1]);
        Assert.False(result.ContainsKey(2));
        Assert.Equal(["c"], result[3]);
    }

    [Fact]
    public void Apply_OmitsEmptyLists_AndReturnsANewDictionary()
    {
        var src = Pages((0, ["a"]), (1, []));
        var result = AnnotationPageRemap.Apply(src, [0, 1]);
        Assert.Single(result);
        Assert.NotSame(src[0], result[0]);   // lists are copied, not shared
        src[0].Add("later");
        Assert.Equal(["a"], result[0]);
    }

    [Fact]
    public void OldToNew_InvertsTheMapping_AndSkipsInsertedAndDeleted()
    {
        var map = AnnotationPageRemap.OldToNew(AnnotationPageRemap.ForInsert(3, 1));
        Assert.Equal(0, map[0]);
        Assert.Equal(2, map[1]);
        Assert.Equal(3, map[2]);
        Assert.Equal(3, map.Count);

        var del = AnnotationPageRemap.OldToNew(AnnotationPageRemap.ForDelete(3, [1]));
        Assert.False(del.ContainsKey(1));
        Assert.Equal(1, del[2]);
    }
    // The render dims of each page (the canvas frame its annotation coordinates are measured
    // against) have to follow the page too, or a page the user has not viewed since the reload
    // has no frame and its annotations are skipped when the document is saved.
    [Fact]
    public void RemapValues_Delete_CarriesRenderDimsToTheNewIndexes()
    {
        var dims = new Dictionary<int, (int w, int h)> { [0] = (100, 200), [1] = (300, 400), [2] = (500, 600) };
        var result = AnnotationPageRemap.RemapValues(dims, AnnotationPageRemap.ForDelete(3, [0]));
        Assert.Equal(2, result.Count);
        Assert.Equal((300, 400), result[0]);
        Assert.Equal((500, 600), result[1]);
    }

    [Fact]
    public void RemapValues_InsertAndMove()
    {
        var dims = new Dictionary<int, (int w, int h)> { [0] = (1, 1), [1] = (2, 2), [2] = (3, 3) };

        var inserted = AnnotationPageRemap.RemapValues(dims, AnnotationPageRemap.ForInsert(3, 1));
        Assert.Equal((1, 1), inserted[0]);
        Assert.False(inserted.ContainsKey(1));   // the blank page has never been rendered
        Assert.Equal((2, 2), inserted[2]);
        Assert.Equal((3, 3), inserted[3]);

        var moved = AnnotationPageRemap.RemapValues(dims, AnnotationPageRemap.ForMove(3, 0, 2));
        Assert.Equal((2, 2), moved[0]);
        Assert.Equal((3, 3), moved[1]);
        Assert.Equal((1, 1), moved[2]);
    }

    // Straighten replaces one page with a new picture of itself, that page's own marks burned in
    // before the warp. The other pages are untouched and must keep their unsaved marks at the same
    // index; the replaced page's overlays must go (they are in the picture now, no duplicates).
    [Fact]
    public void ReplacePage_KeepsEveryOtherPagesMarks_AndDropsTheReplacedPagesOverlays()
    {
        var src = Pages((0, ["a"]), (1, ["b1", "b2"]), (2, ["c"]), (3, ["d"]));
        var map = AnnotationPageRemap.ForReplacePage(4, 1);
        Assert.Equal([0, -1, 2, 3], map);

        var result = AnnotationPageRemap.Apply(src, map);
        Assert.Equal(3, result.Count);
        Assert.Equal(["a"], result[0]);
        Assert.False(result.ContainsKey(1));
        Assert.Equal(["c"], result[2]);
        Assert.Equal(["d"], result[3]);
    }

    [Fact]
    public void ReplacePage_KeepsOtherPagesRenderDims_AndUndoTargets()
    {
        var dims = new Dictionary<int, (int w, int h)> { [0] = (1, 1), [1] = (2, 2), [2] = (3, 3) };
        var map = AnnotationPageRemap.ForReplacePage(3, 2);

        var kept = AnnotationPageRemap.RemapValues(dims, map);
        Assert.Equal((1, 1), kept[0]);
        Assert.Equal((2, 2), kept[1]);
        Assert.False(kept.ContainsKey(2));   // the new picture gets a fresh frame when it renders

        var oldToNew = AnnotationPageRemap.OldToNew(map);
        Assert.Equal(0, oldToNew[0]);
        Assert.Equal(1, oldToNew[1]);
        Assert.False(oldToNew.ContainsKey(2));   // undo entries for the replaced page's overlays go
    }

    [Fact]
    public void ReplacePage_OutOfRange_IsTheIdentity()
    {
        Assert.Equal([0, 1, 2], AnnotationPageRemap.ForReplacePage(3, 5));
        Assert.Equal([0, 1, 2], AnnotationPageRemap.ForReplacePage(3, -1));
    }

    [Fact]
    public void RemapValues_SkipsPagesWithoutAValue_AndLeavesTheInputAlone()
    {
        var dims = new Dictionary<int, (int w, int h)> { [2] = (5, 6) };
        var result = AnnotationPageRemap.RemapValues(dims, AnnotationPageRemap.ForDelete(3, [1]));
        Assert.Single(result);
        Assert.Equal((5, 6), result[1]);
        Assert.Equal((5, 6), dims[2]);
    }
}
