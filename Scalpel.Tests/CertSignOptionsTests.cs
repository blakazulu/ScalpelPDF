using Scalpel.Services;
using Xunit;

namespace Scalpel.Tests;

/// <summary>The option mapping behind SignWithCertificateAsync (Task 10's split of ToolsSign_Click).</summary>
public class CertSignOptionsTests
{
    [Theory]
    [InlineData("Str_Sign_VisOff", CertVisiblePosition.Off)]
    [InlineData("Str_Sign_VisBR", CertVisiblePosition.BottomRight)]
    [InlineData("Str_Sign_VisBL", CertVisiblePosition.BottomLeft)]
    [InlineData("Str_Sign_VisTR", CertVisiblePosition.TopRight)]
    [InlineData("Str_Sign_VisTL", CertVisiblePosition.TopLeft)]
    [InlineData("", CertVisiblePosition.Off)]
    [InlineData(null, CertVisiblePosition.Off)]
    [InlineData("nonsense", CertVisiblePosition.Off)]
    public void PositionFromKey_MapsTheOptionKeys(string? key, CertVisiblePosition expected)
        => Assert.Equal(expected, CertSignOptions.PositionFromKey(key));

    [Fact]
    public void AppearanceFor_Off_IsInvisible()
        => Assert.Null(CertSignOptions.AppearanceFor(CertVisiblePosition.Off, 612, 792, "x"));

    [Theory]
    [InlineData(CertVisiblePosition.BottomRight, 376, 36)]
    [InlineData(CertVisiblePosition.BottomLeft, 36, 36)]
    [InlineData(CertVisiblePosition.TopRight, 376, 692)]
    [InlineData(CertVisiblePosition.TopLeft, 36, 692)]
    public void AppearanceFor_PutsA200By64BoxInTheCorner(CertVisiblePosition pos, double x1, double y1)
    {
        var a = CertSignOptions.AppearanceFor(pos, 612, 792, null)!;
        Assert.Equal(x1, a.X1, 3);
        Assert.Equal(y1, a.Y1, 3);
        Assert.Equal(x1 + 200, a.X2, 3);
        Assert.Equal(y1 + 64, a.Y2, 3);
        Assert.True(a.ShowName);
        Assert.True(a.ShowDate);
        Assert.Null(a.Reason);
    }

    [Fact]
    public void AppearanceFor_ClampsOnATinyPage()
    {
        var a = CertSignOptions.AppearanceFor(CertVisiblePosition.TopRight, 100, 50, null)!;
        Assert.Equal(0, a.X1);
        Assert.Equal(0, a.Y1);
    }

    [Theory]
    [InlineData("  Approved  ", "Approved")]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void AppearanceFor_TrimsTheReason(string? reason, string? expected)
        => Assert.Equal(expected, CertSignOptions.AppearanceFor(CertVisiblePosition.BottomLeft, 612, 792, reason)!.Reason);

    [Fact]
    public void SignedCopyPath_IsNextToTheOriginal()
    {
        string orig = System.IO.Path.Combine("C:\\docs", "lease.pdf");
        Assert.Equal(System.IO.Path.Combine("C:\\docs", "lease-signed.pdf"),
            CertSignOptions.SignedCopyPath(orig, _ => false));
    }

    [Fact]
    public void SignedCopyPath_NeverOverwrites()
    {
        string dir = "C:\\docs";
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            System.IO.Path.Combine(dir, "lease-signed.pdf"),
            System.IO.Path.Combine(dir, "lease-signed-2.pdf"),
        };
        Assert.Equal(System.IO.Path.Combine(dir, "lease-signed-3.pdf"),
            CertSignOptions.SignedCopyPath(System.IO.Path.Combine(dir, "lease.pdf"), taken.Contains));
    }

    [Fact]
    public void FolderIsWritable_TrueForATempFolder_AndLeavesNothingBehind()
    {
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "scalpel-wtest-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            Assert.True(CertSignOptions.FolderIsWritable(dir));
            Assert.Empty(System.IO.Directory.GetFileSystemEntries(dir));
        }
        finally { System.IO.Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData(@"Z:\no\such\folder\scalpel-7f3a")]
    public void FolderIsWritable_FalseForAMissingFolder(string? dir)
        => Assert.False(CertSignOptions.FolderIsWritable(dir));
}
