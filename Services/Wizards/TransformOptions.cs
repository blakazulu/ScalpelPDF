namespace Scalpel.Services.Wizards
{
    /// <summary>
    /// The Transform form ("Rotate, scale, flip") as typed, parsed exactly as the old dialog
    /// (MainWindow.ToolsTransform_Click) parsed it: a quarter-turn choice, a fine angle clamped to
    /// -45..45 degrees, a scale clamped to 10..400 %, two flips, "resize page to fit" and a page
    /// range ("2-5", "3", blank = every page). Used by both the dialog and the Organize pages panel
    /// (MainWindow.OrganizePanel.cs), which then run MainWindow.DoTransform.
    /// <para>Not to be confused with <see cref="Scalpel.Services.TransformOptions"/>, the service's
    /// own options; <see cref="ToService"/> converts to it.</para>
    /// </summary>
    public sealed record TransformOptions(int QuarterTurns, int FineAngle, int ScalePercent, bool FlipH, bool FlipV, bool ResizePage, string Range)
    {
        /// <summary>The panel's rotation choices (string keys): no turn, 90, 180 and 270 degrees clockwise.</summary>
        public static readonly string[] RotationKeys = ["Str_Tf_Rot0", "Str_Tf_Rot90", "Str_Tf_Rot180", "Str_Tf_Rot270"];

        /// <summary>
        /// Parses the form's values. <paramref name="rotation"/> is one of <see cref="RotationKeys"/> or
        /// one of the dialog's literal options ("0°", "90° CW", "180°", "270° CW"); anything else is
        /// no turn. Unparseable numbers fall back to the dialog's defaults (angle 0, scale 100).
        /// </summary>
        public static TransformOptions FromFields(string? rotation, string? fineAngle, string? scale,
            bool flipH, bool flipV, bool resizePage, string? range)
        {
            int turns = rotation switch
            {
                "90° CW" or "Str_Tf_Rot90" => 1,
                "180°" or "Str_Tf_Rot180" => 2,
                "270° CW" or "Str_Tf_Rot270" => 3,
                _ => 0,
            };
            int angle = Math.Max(-45, Math.Min(45, ParseInt(fineAngle, 0)));
            int percent = Math.Max(10, Math.Min(400, ParseInt(scale, 100)));
            return new TransformOptions(turns, angle, percent, flipH, flipV, resizePage, range ?? "");
        }

        /// <summary>True when applying would change nothing (no turn, no angle, 100 %, no flip): the dialog's "nothing to do".</summary>
        public bool IsNoOp => QuarterTurns == 0 && FineAngle == 0 && ScalePercent == 100 && !FlipH && !FlipV;

        /// <summary>
        /// Parses a "from-to" / "from" page range into 1-based inclusive bounds (null on either side =
        /// open-ended). Blank or unparseable = the whole document. (Was MainWindow.ParsePageRange.)
        /// </summary>
        public static (int? From, int? To) ParseRange(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return (null, null);
            var parts = s!.Split(new[] { '-', '–', ':' }, 2);
            int? from = int.TryParse(parts[0].Trim(), out int a) && a > 0 ? a : (int?)null;
            int? to = parts.Length > 1 && int.TryParse(parts[1].Trim(), out int b) && b > 0 ? b : (int?)null;
            return (from, to);
        }

        /// <summary>The service's options for these values.</summary>
        public Scalpel.Services.TransformOptions ToService()
        {
            var (from, to) = ParseRange(Range);
            return new Scalpel.Services.TransformOptions
            {
                QuarterTurns = QuarterTurns,
                FineAngleDegrees = FineAngle,
                Scale = ScalePercent / 100.0,
                FlipHorizontal = FlipH,
                FlipVertical = FlipV,
                ResizePage = ResizePage,
                FromPage = from,
                ToPage = to,
            };
        }

        private static int ParseInt(string? s, int fallback) => int.TryParse(s, out int v) ? v : fallback;
    }
}
