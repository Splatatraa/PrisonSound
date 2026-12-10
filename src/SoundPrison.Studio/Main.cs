using System.IO.Pipes;
using Godot;
using SoundPrison.Core;
using SoundPrison.Pipeline;

namespace SoundPrison.Studio;

public partial class Main : Node
{
    public override void _Ready()
    {
        var arguments = OS.GetCmdlineUserArgs();
        if (arguments.Length > 0 && arguments[0] == "--render")
        {
            CallDeferred(MethodName.RenderDeferred, arguments.Length > 1 ? arguments[1] : "");
            return;
        }
        var studio = new StudioPanel();
        AddChild(studio);
    }

    private async void RenderDeferred(string configuration)
    {
        try { await Render(configuration); GetTree().Quit(0); }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(2); }
    }

    private async Task Render(string configuration)
    {
        var request = StudioJson.Read<RenderRequest>(configuration);
        var replay = StudioJson.Read<Replay>(request.Replay);
        int frames = request.Video.Frames(replay.Spec.Duration);
        var pixelSize = new Vector2I(request.Video.Width, request.Video.Height);
        var surface = new SubViewport
        {
            Size = pixelSize, Disable3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            Msaa2D = Viewport.Msaa.Disabled
        };
        AddChild(surface);
        var painter = new ScenePainter();
        surface.AddChild(painter);
        painter.Configure(replay, pixelSize, request.Visual, bass: request.Bass);
        Directory.CreateDirectory(request.OutputDirectory);
        var captures = Shots(replay, request.Video.Fps, frames);
        await using var pipe = request.PipeName is null ? null :
            new NamedPipeClientStream(".", request.PipeName, PipeDirection.Out);
        pipe?.Connect(15000);
        Engine.MaxFps = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            painter.At(frame / (double)request.Video.Fps);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = surface.GetTexture().GetImage();
            if (image.GetWidth() != pixelSize.X || image.GetHeight() != pixelSize.Y)
                throw new InvalidDataException("Godot returned a capture of the wrong size.");
            if (pipe is not null)
            {
                if (image.GetFormat() != Image.Format.Rgba8)
                    image.Convert(Image.Format.Rgba8);
                pipe.Write(image.GetData());
            }
            else
                Save(image, Path.Combine(request.OutputDirectory, $"frame-{frame:000000}.png"));
            if (request.Captures && captures.TryGetValue(frame, out var names))
                foreach (var name in names)
                    Save(image, Path.Combine(request.OutputDirectory, $"shot-{name}-{frame:000000}.png"));
            if (frame % 300 == 0)
                GD.Print($"Capture {frame}/{frames}");
        }
        pipe?.Flush();
        GD.Print($"Capture terminée · {frames} images");
    }

    private static void Save(Image image, string path)
    {
        if (image.SavePng(path) is not Error.Ok)
            throw new IOException($"Could not write {path}.");
    }

    private static Dictionary<int, List<string>> Shots(Replay replay, int fps, int total)
    {
        var shots = new Dictionary<int, List<string>>();
        void Set(double time, string name)
        {
            int frame = Math.Clamp((int)Math.Ceiling(time * fps), 0, total - 1);
            if (!shots.TryGetValue(frame, out var labels))
                shots[frame] = labels = [];
            labels.Add(name);
        }
        Set(0, "01-initial");
        Set(replay.Spec.Duration - 1, "07-conclusion");
        foreach (var (kind, name) in new[] { (EventKind.Impact, "02-impact"), (EventKind.Crossing, "03-escape"),
            (EventKind.BandExit, "03-escape"), (EventKind.BandCleared, "04-fermeture"),
            (EventKind.CavernPass, "03-passage"), (EventKind.CavernBlocked, "04-blocage"), (EventKind.CavernMiss, "08-tentative"),
            (EventKind.Chain, "04-chain"), (EventKind.FinalEscape, "05-release") })
            if (replay.Events.FirstOrDefault(e => e.Kind == kind) is { } item)
                Set(item.Time + 0.085, name);
        if (replay.Events.LastOrDefault(e => e.Kind == EventKind.FinalEscape) is { } finale)
            Set(finale.Time + 1.4, "06-freedom");
        return shots;
    }
}
