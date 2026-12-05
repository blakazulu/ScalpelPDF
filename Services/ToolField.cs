namespace Scalpel
{
    public enum ToolFieldKind { Text, Int, Password, Combo, Check }

    public sealed class ToolField
    {
        public ToolField(string label, ToolFieldKind kind, string? value = null,
            string[]? options = null, bool isChecked = false)
        {
            Label = label; Kind = kind; Value = value ?? ""; Options = options; Checked = isChecked;
        }
        public string Label { get; }
        public ToolFieldKind Kind { get; }
        public string Value { get; set; }
        public string[]? Options { get; }
        public bool Checked { get; set; }
    }
}
