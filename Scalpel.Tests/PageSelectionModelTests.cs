using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class PageSelectionModelTests
    {
        [Fact]
        public void PlainClick_SelectsOnlyThatPage_AndMovesAnchor()
        {
            var r = PageSelectionModel.Click(10, [1, 2, 5], anchor: 1, clicked: 7, PageSelectionModel.ClickKind.Plain);
            Assert.Equal([7], r.Selected);
            Assert.Equal(7, r.Anchor);
        }

        [Fact]
        public void PlainClick_OnAnAlreadySelectedPage_LeavesOnlyThatPage()
        {
            // Ctrl-click 2 and 4, then a plain click on 4: 2 must drop out.
            var r = PageSelectionModel.Click(10, [2, 4], anchor: 4, clicked: 4, PageSelectionModel.ClickKind.Plain);
            Assert.Equal([4], r.Selected);
            Assert.Equal(4, r.Anchor);
        }

        [Fact]
        public void CtrlClick_RemovingTheFirstSelectedPage_KeepsTheOthers()
        {
            var r = PageSelectionModel.Click(10, [2, 4, 6], anchor: 2, clicked: 2, PageSelectionModel.ClickKind.Toggle);
            Assert.Equal([4, 6], r.Selected);
        }

        [Fact]
        public void CtrlClick_AddsAnUnselectedPage_AndMovesAnchor()
        {
            var r = PageSelectionModel.Click(10, [1, 5], anchor: 1, clicked: 3, PageSelectionModel.ClickKind.Toggle);
            Assert.Equal([1, 3, 5], r.Selected);
            Assert.Equal(3, r.Anchor);
        }

        [Fact]
        public void CtrlClick_RemovesASelectedPage()
        {
            var r = PageSelectionModel.Click(10, [1, 3, 5], anchor: 1, clicked: 3, PageSelectionModel.ClickKind.Toggle);
            Assert.Equal([1, 5], r.Selected);
            Assert.Equal(3, r.Anchor);
        }

        [Fact]
        public void CtrlClick_OnTheOnlySelectedPage_LeavesNothingSelected()
        {
            var r = PageSelectionModel.Click(10, [4], anchor: 4, clicked: 4, PageSelectionModel.ClickKind.Toggle);
            Assert.Empty(r.Selected);
        }

        [Fact]
        public void ShiftClick_SelectsTheRangeFromTheAnchor_InEitherDirection_AndKeepsTheAnchor()
        {
            var down = PageSelectionModel.Click(10, [2], anchor: 2, clicked: 5, PageSelectionModel.ClickKind.Range);
            Assert.Equal([2, 3, 4, 5], down.Selected);
            Assert.Equal(2, down.Anchor);

            var up = PageSelectionModel.Click(10, [6], anchor: 6, clicked: 3, PageSelectionModel.ClickKind.Range);
            Assert.Equal([3, 4, 5, 6], up.Selected);
            Assert.Equal(6, up.Anchor);
        }

        [Fact]
        public void ShiftClick_ReplacesTheOldSelection_AndASecondShiftClickPivotsOnTheSameAnchor()
        {
            var first = PageSelectionModel.Click(10, [0, 8], anchor: 4, clicked: 6, PageSelectionModel.ClickKind.Range);
            Assert.Equal([4, 5, 6], first.Selected);
            var second = PageSelectionModel.Click(10, first.Selected, first.Anchor, clicked: 2, PageSelectionModel.ClickKind.Range);
            Assert.Equal([2, 3, 4], second.Selected);
            Assert.Equal(4, second.Anchor);
        }

        [Fact]
        public void CtrlShiftClick_AddsTheRangeToTheSelection()
        {
            var r = PageSelectionModel.Click(10, [0], anchor: 4, clicked: 6, PageSelectionModel.ClickKind.RangeAdd);
            Assert.Equal([0, 4, 5, 6], r.Selected);
            Assert.Equal(4, r.Anchor);
        }

        [Fact]
        public void ShiftClick_WithNoValidAnchor_SelectsJustTheClickedPage()
        {
            var r = PageSelectionModel.Click(10, [], anchor: -1, clicked: 3, PageSelectionModel.ClickKind.Range);
            Assert.Equal([3], r.Selected);
            Assert.Equal(3, r.Anchor);

            var stale = PageSelectionModel.Click(4, [1], anchor: 9, clicked: 2, PageSelectionModel.ClickKind.Range);
            Assert.Equal([2], stale.Selected);
            Assert.Equal(2, stale.Anchor);
        }

        [Fact]
        public void ClickOutsideTheDocument_ChangesNothing()
        {
            var r = PageSelectionModel.Click(5, [1, 2], anchor: 1, clicked: 7, PageSelectionModel.ClickKind.Plain);
            Assert.Equal([1, 2], r.Selected);
            Assert.Equal(1, r.Anchor);
        }

        [Fact]
        public void CurrentSelection_IsNormalised()
        {
            var r = PageSelectionModel.Click(5, [4, 9, 1, 1, -2], anchor: 1, clicked: 2, PageSelectionModel.ClickKind.Toggle);
            Assert.Equal([1, 2, 4], r.Selected);
        }

        [Theory]
        [InlineData(false, false, PageSelectionModel.ClickKind.Plain)]
        [InlineData(true, false, PageSelectionModel.ClickKind.Toggle)]
        [InlineData(false, true, PageSelectionModel.ClickKind.Range)]
        [InlineData(true, true, PageSelectionModel.ClickKind.RangeAdd)]
        public void KindFor_MapsTheModifierKeys(bool ctrl, bool shift, PageSelectionModel.ClickKind expected)
            => Assert.Equal(expected, PageSelectionModel.KindFor(ctrl, shift));
    }
}
