using System.Runtime.CompilerServices;
using CushtyUI.Imaging;

namespace CushtyUI.Tests;

/// <summary>
/// The render thread's image cache lets go of an image once it's disposed, even if nothing draws it again: an app
/// that replaces an animating image with a new one each frame and disposes the old (a browser's animated SVG) kept
/// every frame's pixels for the session, as the cache dropped a disposed image only when its id was resolved again.
/// </summary>
public class ImageCacheTests
{
    [Test]
    public async Task ALargeImageGrowsTheAtlasOnceAndLeavesEarlierRowsInPlace()
    {
        var page = new ImageCache(64, 512).Page;
        await Assert.That(page.Allocate(1, 2, out int x, out int y)).IsTrue();
        page.Blit([1, 2, 3, 4, 5, 6, 7, 8], 1, 2, x, y);
        int version = page.Version;

        // The old rows and the padding put this past 256 even though the image alone fits.
        bool placed = page.Allocate(200, 253, out int left, out int top);
        await Assert.That(placed).IsTrue();
        await Assert.That((left, top)).IsEqualTo((0, 3));
        await Assert.That(page.Size).IsEqualTo(512);
        await Assert.That(page.Version).IsEqualTo(version + 1);
        await Assert.That(page.Pixels[page.Size * 4]).IsEqualTo((byte)5);
        await Assert.That(page.TryTakeDirty(out _, out _, out _, out _)).IsFalse();
    }

    [Test]
    public async Task AtlasGrowthStopsAtTheMaximumEvenWhenItIsBetweenDoublings()
    {
        var page = new ImageCache(64, 300).Page;
        await Assert.That(page.Allocate(299, 299, out _, out _)).IsTrue();
        await Assert.That(page.Size).IsEqualTo(300);
        await Assert.That(page.Allocate(1, 1, out _, out _)).IsFalse();
    }

    [Test]
    public async Task ADisposedImageIsLetGoThoughNothingAsksForItAgain()
    {
        var cache = new ImageCache();
        var gone = new List<WeakReference>();
        for (int frame = 0; frame < 200; frame++)
        {
            gone.Add(DrawOnceAndDispose(cache));
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int kept = gone.Count(image => image.IsAlive);

        // The last few may wait for the next sweep; the rest are collected.
        await Assert.That(kept).IsLessThan(gone.Count / 2);
    }

    [Test]
    public async Task AnImageStillShownIsResolvedAfterASweep()
    {
        var cache = new ImageCache();
        ImageSource shown = ImageSource.FromPixels(2, 2, new byte[16]);
        await Assert.That(cache.Resolve(shown.Id)).IsSameReferenceAs(shown);
        for (int frame = 0; frame < 200; frame++)
        {
            DrawOnceAndDispose(cache);
        }

        await Assert.That(cache.Resolve(shown.Id)).IsSameReferenceAs(shown);
        shown.Dispose();
        await Assert.That(cache.Resolve(shown.Id)).IsNull();
    }

    // Draws a new image once, as one frame would, and disposes it, as the next frame's replacement would.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference DrawOnceAndDispose(ImageCache cache)
    {
        ImageSource image = ImageSource.FromPixels(64, 64, new byte[64 * 64 * 4]);
        cache.Get(cache.Resolve(image.Id)!, 0);
        image.Dispose();
        return new WeakReference(image);
    }
}
