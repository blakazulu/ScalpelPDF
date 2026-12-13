using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

// Straighten drops the straightened page's overlays and undo entries before it reloads. When the
// reload could not keep the change, everything has to go back exactly as it was: every page's
// marks (same lists, same order), the render dims and both undo stacks in their original order.
public sealed class PageStateSnapshotTests
{
    [Fact]
    public void RestoreLists_PutsBackADroppedPage_AndRemovesPagesAddedSince()
    {
        var marks = new Dictionary<int, List<string>> { [0] = ["a"], [1] = ["b1", "b2"], [2] = ["c"] };
        var page0 = marks[0];
        var snap = PageStateSnapshot.CopyLists(marks);

        // What the remap does to a straightened page 1, plus a stray change.
        marks.Remove(1);
        marks[0].Add("later");
        marks[5] = ["new"];

        PageStateSnapshot.RestoreLists(marks, snap);
        Assert.Equal(3, marks.Count);
        Assert.Equal(["a"], marks[0]);
        Assert.Equal(["b1", "b2"], marks[1]);
        Assert.Equal(["c"], marks[2]);
        Assert.False(marks.ContainsKey(5));
        Assert.NotSame(page0, snap[0]);   // the snapshot holds copies, not the live lists
    }

    [Fact]
    public void RestoreValues_PutsBackEveryEntry()
    {
        var dims = new Dictionary<int, (int w, int h)> { [0] = (1, 1), [2] = (3, 3) };
        var snap = PageStateSnapshot.CopyValues(dims);
        dims.Clear();
        dims[1] = (9, 9);

        PageStateSnapshot.RestoreValues(dims, snap);
        Assert.Equal(2, dims.Count);
        Assert.Equal((1, 1), dims[0]);
        Assert.Equal((3, 3), dims[2]);
    }

    [Fact]
    public void RestoreStack_KeepsTheOriginalOrder()
    {
        var stack = new Stack<int>();
        stack.Push(1); stack.Push(2); stack.Push(3);   // 3 on top
        var snap = PageStateSnapshot.CopyStack(stack);

        stack.Push(4);
        stack.Pop(); stack.Pop();

        PageStateSnapshot.RestoreStack(stack, snap);
        Assert.Equal([3, 2, 1], stack.ToArray());
        Assert.Equal(3, stack.Peek());
    }
}
