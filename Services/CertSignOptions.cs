using System.IO;
using System.Security.Cryptography.X509Certificates;

namespace Scalpel.Services
{
    /// <summary>Where the visible box of a certificate signature goes on page 1 (Off = invisible).</summary>
    public enum CertVisiblePosition { Off, BottomRight, BottomLeft, TopRight, TopLeft }

    /// <summary>
    /// Everything a digital-certificate signature needs (MainWindow.SignWithCertificateAsync, the
    /// "do" half of ToolsSign_Click): the signer (a Windows-store certificate with its chain, or a
    /// PFX file and password), the optional trusted timestamp, the visible box, the reason, LTV and
    /// the path of the signed copy. Both the Tools-menu dialogs and the Fill and sign wizard build
    /// one of these. WPF-free; the mapping helpers are unit tested (CertSignOptionsTests).
    /// </summary>
    public sealed class CertSignOptions
    {
        /// <summary>A certificate from the Windows store (when set, the PFX fields are ignored).</summary>
        public X509Certificate2? StoreSigner { get; set; }
        public X509Certificate2[]? StoreChain { get; set; }
        public string? PfxPath { get; set; }
        public string? PfxPassword { get; set; }
        /// <summary>Add an RFC-3161 trusted timestamp (PAdES-T) from <see cref="TimestampUrl"/> (null = the default TSA).</summary>
        public bool Timestamp { get; set; }
        public string? TimestampUrl { get; set; }
        public CertVisiblePosition Visible { get; set; }
        public string? Reason { get; set; }
        /// <summary>Append long-term validation info (the chain + reachable CRLs) after signing.</summary>
        public bool Ltv { get; set; }
        /// <summary>The signed copy. Never the working copy: the signature must not be re-saved.</summary>
        public string OutputPath { get; set; } = "";

        // Box geometry of the visible signature (unchanged from the original ToolsSign_Click).
        private const double BoxW = 200, BoxH = 64, Margin = 36;

        /// <summary>Maps a Visible option key (Str_Sign_VisOff / VisBR / VisBL / VisTR / VisTL) to a position.</summary>
        public static CertVisiblePosition PositionFromKey(string? key) => key switch
        {
            "Str_Sign_VisBR" => CertVisiblePosition.BottomRight,
            "Str_Sign_VisBL" => CertVisiblePosition.BottomLeft,
            "Str_Sign_VisTR" => CertVisiblePosition.TopRight,
            "Str_Sign_VisTL" => CertVisiblePosition.TopLeft,
            _ => CertVisiblePosition.Off,
        };

        /// <summary>
        /// The captioned box for a visible signature: 200 x 64 pt, 36 pt in from the chosen corner of
        /// a <paramref name="pageW"/> x <paramref name="pageH"/> page (PDF user space, y up), clamped
        /// to the page origin. Null for <see cref="CertVisiblePosition.Off"/>.
        /// </summary>
        public static SignatureAppearance? AppearanceFor(CertVisiblePosition pos, double pageW, double pageH, string? reason)
        {
            if (pos == CertVisiblePosition.Off) return null;
            double x1, y1;
            switch (pos)
            {
                case CertVisiblePosition.BottomLeft: x1 = Margin; y1 = Margin; break;
                case CertVisiblePosition.TopRight: x1 = pageW - Margin - BoxW; y1 = pageH - Margin - BoxH; break;
                case CertVisiblePosition.TopLeft: x1 = Margin; y1 = pageH - Margin - BoxH; break;
                default: x1 = pageW - Margin - BoxW; y1 = Margin; break;   // bottom-right
            }
            x1 = Math.Max(0, x1);
            y1 = Math.Max(0, y1);
            return new SignatureAppearance
            {
                X1 = x1, Y1 = y1, X2 = x1 + BoxW, Y2 = y1 + BoxH,
                ShowName = true, ShowDate = true,
                Reason = string.IsNullOrWhiteSpace(reason) ? null : reason!.Trim(),
            };
        }

        /// <summary>
        /// "name-signed.pdf" next to <paramref name="originalPath"/>; if that exists, "name-signed-2.pdf",
        /// "-3" and so on, so a signed copy never overwrites a file.
        /// </summary>
        /// <summary>
        /// True when a file can be created in <paramref name="dir"/> (it exists and the user may write
        /// there), checked by creating and deleting a probe file. Never throws.
        /// </summary>
        public static bool FolderIsWritable(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            try
            {
                if (!Directory.Exists(dir)) return false;
                string probe = Path.Combine(dir, ".scalpel-write-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
                return true;
            }
            catch { return false; }
        }

        public static string SignedCopyPath(string originalPath, Func<string, bool> exists)
        {
            string dir = Path.GetDirectoryName(originalPath) ?? "";
            string name = Path.GetFileNameWithoutExtension(originalPath);
            if (string.IsNullOrEmpty(name)) name = "Untitled";
            string candidate = Path.Combine(dir, name + "-signed.pdf");
            for (int n = 2; exists(candidate) && n < 10000; n++)
                candidate = Path.Combine(dir, $"{name}-signed-{n}.pdf");
            return candidate;
        }
    }
}
