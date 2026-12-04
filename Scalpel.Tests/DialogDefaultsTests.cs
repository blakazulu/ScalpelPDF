using System.Windows;
using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests
{
    public class DialogDefaultsTests
    {
        [Fact]
        public void YesNoCancel_DefaultsToYes_AndEscCancels()
        {
            var (def, cancel) = DialogDefaults.For(MessageBoxButton.YesNoCancel, destructiveYes: false);
            Assert.Equal(MessageBoxResult.Yes, def);
            Assert.Equal(MessageBoxResult.Cancel, cancel);
        }

        [Fact]
        public void YesNoCancel_IgnoresDestructiveFlag()
        {
            var (def, cancel) = DialogDefaults.For(MessageBoxButton.YesNoCancel, destructiveYes: true);
            Assert.Equal(MessageBoxResult.Yes, def);
            Assert.Equal(MessageBoxResult.Cancel, cancel);
        }

        [Fact]
        public void YesNo_DestructiveYes_DefaultsToNo()
        {
            var (def, cancel) = DialogDefaults.For(MessageBoxButton.YesNo, destructiveYes: true);
            Assert.Equal(MessageBoxResult.No, def);
            Assert.Equal(MessageBoxResult.No, cancel);
        }

        [Fact]
        public void YesNo_NonDestructive_DefaultsToYes()
        {
            var (def, cancel) = DialogDefaults.For(MessageBoxButton.YesNo, destructiveYes: false);
            Assert.Equal(MessageBoxResult.Yes, def);
            Assert.Equal(MessageBoxResult.No, cancel);
        }

        [Fact]
        public void OkAndOkCancel_AreUnchanged()
        {
            Assert.Equal((MessageBoxResult.OK, MessageBoxResult.OK), DialogDefaults.For(MessageBoxButton.OK, false));
            Assert.Equal((MessageBoxResult.OK, MessageBoxResult.Cancel), DialogDefaults.For(MessageBoxButton.OKCancel, false));
        }
    }
}
