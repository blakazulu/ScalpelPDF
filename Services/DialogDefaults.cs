using System.Windows;

namespace Scalpel.Services
{
    /// <summary>
    /// Which button Enter and Esc press in a themed dialog. Kept WPF-window-free so it is testable.
    /// Uses the framework's MessageBoxButton/MessageBoxResult, the same types ScalpelDialog takes.
    /// </summary>
    internal static class DialogDefaults
    {
        /// <summary>
        /// Default = the answer Enter gives; Cancel = the answer Esc (or closing the window) gives.
        /// A Yes/No/Cancel prompt defaults to Yes (the save prompt: Enter saves, never discards).
        /// A plain Yes/No prompt defaults to Yes too, unless Yes is destructive (delete, remove a
        /// password, opt in to something), in which case Enter picks No.
        /// </summary>
        public static (MessageBoxResult Default, MessageBoxResult Cancel) For(MessageBoxButton set, bool destructiveYes)
            => set switch
            {
                MessageBoxButton.YesNoCancel => (MessageBoxResult.Yes, MessageBoxResult.Cancel),
                MessageBoxButton.YesNo => (destructiveYes ? MessageBoxResult.No : MessageBoxResult.Yes, MessageBoxResult.No),
                MessageBoxButton.OKCancel => (MessageBoxResult.OK, MessageBoxResult.Cancel),
                _ => (MessageBoxResult.OK, MessageBoxResult.OK),
            };
    }
}
