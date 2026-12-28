using System.Numerics;
using CushtyUI.Compositing;
using CushtyUI.Hosting;
using CushtyUI.Scene;
using CushtyUI.Text.FreeType;

namespace CushtyUI.Tests;

// A plot draws its series' line on the GPU in the text colour, with the area under it fading to its bottom edge,
// and draws again when a value changes in place. A NaN value leaves a gap.
public class PlotTests
{
    private sealed class PlotApp : App<SubMsg>
    {
        public readonly PlotSeries Series = new(5);

        public PlotApp()
        {
            // A rising line from the bottom-left corner to the top-right: 0, 1, 2, 3, 4 over 400 × 200.
            Series.Set([0, 1, 2, 3, 4]);
        }

        protected override void Render()
        {
            Root.Fill(new ColorF(0, 0, 0, 1)).Pad(50);
            Plot(Series, 4, 0.5f).Size(400, 200).TextColor(new ColorF(1, 1, 1, 1)).Label("Prices");
            Box().Size(20, 20).OnClick(new SubMsg(1)).Role(Role.Button).Label("Next");
        }

        public float NextValue;

        protected override void Update(UiContext ui, SubMsg message)
        {
            if (message.Act == 1)
            {
                Series[2] = NextValue;
            }
        }
    }

    private static Compositor ClippedPlot(Vector4 clip, int points, float area)
    {
        var compositor = new Compositor();
        compositor.Apply(CompositorCommand.Viewport(400, 200, 1, 0));
        compositor.Apply(CompositorCommand.Create(1, 0));
        compositor.Apply(CompositorCommand.Set(1, VisualProperty.Bounds, clip, 0));
        compositor.Apply(CompositorCommand.Create(2, 0));
        compositor.Apply(CompositorCommand.Clip(2, 1, 0));
        compositor.Apply(CompositorCommand.Set(2, VisualProperty.Bounds, new Vector4(0, 0, 400, 200), 0));
        compositor.Apply(CompositorCommand.Set(2, VisualProperty.TextColor, Vector4.One, 0));
        compositor.Apply(CompositorCommand.Rects(2, points + 1, 0));
        compositor.Apply(CompositorCommand.Rect(2, CommandKind.PlotStyle, 4, area, 0, 0, 0));
        return compositor;
    }

    [Test]
    [Arguments(0f, 2)]
    [Arguments(0.5f, 3)]
    public async Task ClippedSegmentsKeepRoundEndsAndTheAreaBelowTheLine(float area, int expected)
    {
        var compositor = ClippedPlot(new Vector4(0, 0, 100, 100), 7, area);
        var scene = new CushtyUI.Scene.Scene();
        // Right to left. 300 to 200 is outside, 200 to 100 still draws its end, 100 to 50 is inside.
        Point(0.75f, 0.75f);
        Point(0.5f, 0.75f);
        Point(0.25f, 0.75f);
        Point(0.125f, 0.75f);
        Point(0.1f, float.NaN);
        // Above the clip, with only the area below the line visible.
        Point(0, 1.5f);
        Point(0.125f, 1.5f);
        compositor.Tick(0);
        compositor.BuildScene(scene, 0);
        await Assert.That(scene.QuadCount).IsEqualTo(expected);
        await Assert.That(scene.Quads[0].Kind).IsEqualTo(QuadPrimitive.KindPlot);
        await Assert.That(scene.Quads[0].CornerRadii).IsEqualTo(new Vector4(100, 50, 200, 50));

        void Point(float x, float y) =>
            compositor.Apply(CompositorCommand.Rect(2, CommandKind.PlotPoint, x, y, 0, 0, 0));
    }

    [Test]
    [Arguments(160f, 80f, 0f, 2)]
    [Arguments(156f, 88f, 0f, 4)]
    [Arguments(0f, 400f, 0f, 6)]
    [Arguments(0f, 10f, 0f, 0)]
    [Arguments(150f, 100f, 15f, 6)]
    public async Task PlotTrimsBothEndsButKeepsCrossingsAndTransformedSegments(
        float left, float width, float rotation, int expected)
    {
        var compositor = ClippedPlot(new Vector4(left, 0, width, 200), 7, 0);
        var scene = new CushtyUI.Scene.Scene();
        if (rotation != 0)
        {
            var turn = new Vector4(rotation, 0.5f, 0.5f, 0);
            compositor.Apply(CompositorCommand.Set(2, VisualProperty.Rotation, turn, 0));
        }

        for (int i = 1; i <= 7; i++)
        {
            compositor.Apply(CompositorCommand.Rect(2, CommandKind.PlotPoint, i / 8f, 0.5f, 0, 0, 0));
        }

        compositor.Tick(0);
        compositor.BuildScene(scene, 0);
        await Assert.That(scene.QuadCount).IsEqualTo(expected);
        if (expected == 2)
        {
            await Assert.That(scene.Quads[0].CornerRadii).IsEqualTo(new Vector4(150, 100, 200, 100));
            await Assert.That(scene.Quads[1].CornerRadii).IsEqualTo(new Vector4(200, 100, 250, 100));
        }
    }

    [Test]
    public async Task ThePlotDrawsItsLineAndTheAreaUnderIt()
    {
        using FontLibrary fonts = Headless.BundledFonts();
        var app = new PlotApp();
        using var host = new HeadlessHost(app, new HeadlessOptions { Width = 500, Height = 300, Fonts = fonts });
        host.Settle();
        RectF plot = host.Find("Prices", Role.Image).Bounds;
        await Assert.That(plot.Width).IsEqualTo(400f);

        // The line passes through the middle: (250, 150) in the window.
        var shot = host.Capture();
        await Assert.That((int)shot.Pixel(250, 150)[0]).IsGreaterThan(240);
        // Above it, nothing; under it, the area: brighter near the line than near the bottom.
        await Assert.That((int)shot.Pixel(250, 110)[0]).IsLessThan(5);
        int near = shot.Pixel(250, 160)[0], low = shot.Pixel(250, 240)[0];
        await Assert.That(near).IsGreaterThan(40);
        await Assert.That(low).IsLessThan(near);
        await Assert.That(low).IsGreaterThan(0);

        // A value changed in place: the middle point drops to the bottom and the line goes with it.
        app.NextValue = 0;
        host.Click("Next", Role.Button);
        host.Settle();
        shot = host.Capture();
        await Assert.That((int)shot.Pixel(250, 248)[0]).IsGreaterThan(240);
        await Assert.That((int)shot.Pixel(250, 150)[0]).IsLessThan(5);

        // NaN: no line either side of it, and no area.
        app.NextValue = float.NaN;
        host.Click("Next", Role.Button);
        host.Settle();
        shot = host.Capture();
        await Assert.That((int)shot.Pixel(220, 240)[0]).IsLessThan(5);
        await Assert.That((int)shot.Pixel(100, 225)[0]).IsGreaterThan(240); // the first segment is still there
    }
}
