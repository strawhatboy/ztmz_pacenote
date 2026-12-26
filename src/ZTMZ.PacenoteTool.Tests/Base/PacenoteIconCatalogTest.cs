using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZTMZ.PacenoteTool.Base;

namespace ZTMZ.PacenoteTool.Tests.Base;

public class PacenoteIconCatalogTest
{
    [Fact]
    public void ShippedCatalogResolvesCanonicalAndAliasTokens()
    {
        var catalog = PacenoteIconCatalog.Load();

        Assert.Equal(1, catalog.Version);
        Assert.Equal(128, catalog.IconSize);
        Assert.Equal(354, catalog.IconCount);
        Assert.Equal(721, catalog.AliasCount);

        Assert.True(catalog.TryResolve("rough", out var canonical));
        Assert.Equal("rough", canonical!.CanonicalToken);
        Assert.EndsWith(Path.Combine("icons", "rough.png"), canonical.FilePath);
        Assert.Equal("/pacenote-icons/v1/icons/rough.png", canonical.WebPath);

        Assert.True(catalog.TryResolve("DETAIL_ROUGH.PNG", out var alias));
        Assert.Equal(canonical, alias);
        Assert.True(catalog.TryResolve("system_collision_severe", out var systemAlias));
        Assert.Equal("collision_severe", systemAlias!.CanonicalToken);
        Assert.False(catalog.TryResolve("../../rough", out _));
        Assert.False(catalog.TryResolve("unknown_token", out _));

        var canonicalIcons = catalog.GetCanonicalIcons();
        Assert.Equal(catalog.IconCount, canonicalIcons.Count);
        Assert.Equal(catalog.IconCount, canonicalIcons.Select(icon => icon.CanonicalToken).Distinct().Count());
        Assert.Equal("rough", catalog.TokenMap["detail_rough"]);
        Assert.All(canonicalIcons, icon => Assert.StartsWith(PacenoteIconCatalog.WebRequestPath, icon.WebPath));
    }

    [Fact]
    public void EveryCanonicalIconHasDistinctArtworkAndItsPublishedHashMatchesThePng()
    {
        var catalog = PacenoteIconCatalog.Load();
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(catalog.AssetRoot, "manifest.json")));
        var icons = manifest.RootElement.GetProperty("icons");
        var artwork = new Dictionary<string, string>();
        var pixels = new byte[128 * 128 * 4];
        Assert.Equal(354, icons.EnumerateObject().Count());
        foreach (var icon in icons.EnumerateObject())
        {
            Assert.True(catalog.TryResolve(icon.Name, out var reference), icon.Name);
            Assert.Equal(icon.Name, reference!.CanonicalToken);
            var bytes = File.ReadAllBytes(reference.FilePath);
            var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Assert.Equal(digest, icon.Value.GetProperty("sha256").GetString());
            Assert.Equal($"{reference.WebPath}?v={digest}", reference.WebUrl);

            // Compare decoded pixels so metadata or compression cannot mask a duplicate.
            using var stream = new MemoryStream(bytes);
            var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            Assert.Equal(128, frame.PixelWidth);
            Assert.Equal(128, frame.PixelHeight);
            new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0).CopyPixels(pixels, 128 * 4, 0);
            var signature = Convert.ToHexStringLower(SHA256.HashData(pixels));
            Assert.False(artwork.TryGetValue(signature, out var other), $"{icon.Name} duplicates {other}.");
            artwork.Add(signature, icon.Name);
        }
    }
}
