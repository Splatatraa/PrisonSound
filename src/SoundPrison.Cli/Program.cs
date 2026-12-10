using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using SoundPrison.Audio;
using SoundPrison.Core;
using SoundPrison.Pipeline;

if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
{
    Console.WriteLine("""
        Sound Prison Studio
          doctor
          simulate --seed 42 --rings 24 --output replay.json
          simulate --spec presets/sol-cadre-fixe-61.json --output outputs/sol-replay.json
          search   --seed 42 --candidates 1000 --output search.json
          render   --replay replay.json --output outputs/render
          demo     --output outputs/demo
          batch    --count 10 --output outputs/batch --theme rotate
          compose  --style MelodicHouse --output outputs/music
          audition --replay replay.json --output outputs/audition
          validate --input video.mp4
          resume   --job outputs/batch/job.json
          stats    --manifest outputs/demo/sound-prison.json --input metrics.json
          studio
          benchmark
        Options: --job config.json --duration 65 --width 1080 --height 1920 --fps 60
                 --capture pipe|png --encoder libx264|h264_nvenc --source track.wav
                 --music-seed 63 --replay replay.json --workers 4
                 --variant Sol|Cavern|Bands|Chain --layers 5000 --wall Marked|Light|Deep
                 --offset seconds --release-at seconds (repère dans l'extrait)
                 --relaxed --theme violet|night|emerald|obsidian
        """);
    return 0;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, input) => { input.Cancel = true; stop.Cancel(); };
try
{
    string command = args[0];
    var options = new Arguments(args[1..]);
    var tools = Toolchain.Locate();
    var production = new Production(tools);
    if (command == "doctor")
    {
        Console.WriteLine($"{Environment.OSVersion} · {Environment.ProcessorCount} threads · .NET {Environment.Version}");
        foreach (var (tool, param) in new[] { (tools.Godot, "--version"), (tools.Ffmpeg, "-version"), (tools.Ffprobe, "-version") })
        {
            var result = await ExternalTool.RunAsync(tool, [param], stop.Token);
            Console.WriteLine($"{result.StandardOutput.Split('\n')[0].Trim()} [{tool}]");
        }
        return 0;
    }

    var variant = options.Enum("variant", Variant.Chain);
    SimulationSpec? replaySpec = null;
    if (options.Maybe("replay") is { } replayPath && command is ("render" or "audition"))
    {
        replaySpec = StudioJson.Read<Replay>(replayPath).Spec;
        if (!options.Has("variant"))
            variant = replaySpec.Variant;
    }
    bool cavern = variant == Variant.Cavern;
    var search = new SearchOptions(options.Ulong("seed", 1),
        options.Int("candidates", cavern ? 10000 : command is "demo" or "search" ? 1000 : 500), options.Int("rings", 24),
        options.Double("duration", variant == Variant.Sol ? replaySpec?.Duration ?? 61 : cavern ? replaySpec?.Duration ?? 60 : 65), variant, options.Int("workers", 4), 3,
        !options.Has("relaxed"), RequireFinal: !options.Has("no-final"), Layers: options.Int("layers", 5000),
        ReleaseAt: options.Has("release-at") ? options.Double("release-at", 52) : null);
    var visual = new VisualSettings(options.Get("theme", "violet"), options.Double("glow", 0.8), options.Double("particles", 0.8),
        options.Double("shake", 0.35), options.Double("ring-width", 1), options.Get("counter", "count"), options.Get("hook", ""),
        Wave: options.Double("wave", 0.86));
    var video = new VideoSettings(options.Int("width", 1080), options.Int("height", 1920), options.Int("fps", 60),
        options.Get("encoder", "libx264"), options.Get("capture", "pipe"), options.Get("renderer", "gl_compatibility"));
    var audio = new AudioSettings(options.Double("cutoff", 1200), options.Double("dry", 0.2),
        options.Double("audio-open", cavern ? 0.120 : 0.060),
        options.Double("audio-close", cavern ? 0.350 : search.Variant == Variant.Bands || options.Has("wall") ? 0.240 : 0.220),
        options.Double("effects", 0.66),
        options.Enum("filter", FilterMode.LowPass),
        options.Maybe("wall") is null ? null : options.Enum("wall", WallProfile.Marked));
    var style = options.Enum("style", Style.MelodicHouse);
    ulong musicSeed = options.Ulong("music-seed", 63);
    if (command is "simulate" or "search")
    {
        var marks = Enumerable.Range(0, (int)Math.Ceiling(search.Duration * 2))
            .Select(i => new MusicalMark(i / 2.0, i == 112 ? 3 : i % 4 == 0 ? 2 : 1)).ToArray();
        if (command == "simulate")
        {
            var spec = options.Maybe("spec") is { } specPath ? StudioJson.Read<SimulationSpec>(specPath) :
                Search.Generate(search, search.Seed, marks);
            var result = Physics.Run(spec, true, stop.Token);
            StudioJson.Write(options.Get("output", "outputs/replay.json"), result);
            Print(new { result.Spec.Seed, Rings = result.Spec.Rings.Length, Events = result.Events.Length,
                First = result.Events.FirstOrDefault(item => item.Kind is EventKind.Crossing or EventKind.BandExit or EventKind.CavernPass)?.Time,
                Final = result.Events.LastOrDefault(item => item.Kind == EventKind.FinalEscape)?.Time, Hash = result.Hash() });
        }
        else
        {
            var report = Search.Find(search, marks, stop.Token);
            StudioJson.Write(options.Get("output", "outputs/search.json"), report);
            Print(new { report.Accepted, report.Seconds, report.Rejected, Selected = report.Selected.Select(c => new
            { c.Seed, c.First, c.Final, c.Events, Score = c.Score.Total }) });
            return report.Selected.Length == 0 ? 3 : 0;
        }
        return 0;
    }

    if (command == "compose")
    {
        string target = options.Get("output", "outputs/music");
        Directory.CreateDirectory(target);
        var music = Music.Compose(musicSeed, search.Duration, style, options.Has("stems") ?
            (name, stem) => Music.WriteWav(Path.Combine(target, name + ".wav"), stem) : null);
        Music.WriteWav(Path.Combine(target, "composition.wav"), music.Stereo);
        StudioJson.Write(Path.Combine(target, "music.json"), new { music.Bpm, music.Rights, music.Marks });
        return 0;
    }

    if (command == "audition")
    {
        var replay = StudioJson.Read<Replay>(options.Required("replay"));
        replay.Validate();
        if (replay.Spec.DisplayLayers is null)
            throw new ArgumentException("Audition compares wall profiles on a Bands or Cavern replay.");
        string target = Path.GetFullPath(options.Get("output", "outputs/audition"));
        Directory.CreateDirectory(target);
        var request = new ProductionRequest(target, search with { Duration = replay.Spec.Duration }, video, visual,
            audio, musicSeed, style, options.Maybe("source"), SourceOffset: options.Double("offset", 0));
        var track = await production.GetMusicAsync(request, target, stop.Token);
        Music.WriteWav(Path.Combine(target, "original.wav"), track.Stereo);
        Music.WriteWav(Path.Combine(target, "mix.wav"), Mixer.Render(replay, track.Stereo, audio, stop.Token));
        foreach (var profile in Enum.GetValues<WallProfile>())
        {
            string path = Path.Combine(target, $"mur-{profile.ToString().ToLowerInvariant()}.wav");
            var signal = Mixer.Render(replay, track.Stereo, audio with { Wall = profile, Effects = 0 }, stop.Token);
            if (replay.Spec.Variant != Variant.Cavern)
            {
                Music.WriteWav(path, signal);
                continue;
            }
            string unnormalized = Path.Combine(target, $"mur-{profile.ToString().ToLowerInvariant()}.raw.wav");
            Music.WriteWav(unnormalized, signal);
            try { await production.NormalizeAsync(unnormalized, path, signal.Length / 2, stop.Token); }
            finally { File.Delete(unnormalized); }
        }
        return 0;
    }

    if (command == "validate")
    {
        var result = await production.ValidateAsync(options.Required("input"), video, search.Duration,
            (int)Math.Round(search.Duration * Music.SampleRate), stop.Token);
        Print(result);
        return 0;
    }

    if (command == "benchmark")
    {
        var results = new List<object>();
        bool bands = search.Variant == Variant.Bands;
        foreach (int count in bands ? new[] { 5000, 20000, 105000 } : new[] { 24, 100, 1000, 5000 })
        {
            var durations = new List<double>();
            int failed = 0, events = 0;
            for (int i = 0; i < 13; i++)
            {
                var tuning = bands ? search with { Layers = count } : search with { Rings = count };
                var spec = Search.Generate(tuning, (ulong)i + 63, []);
                var watch = Stopwatch.StartNew();
                try { events += Physics.Run(spec, false, stop.Token).Events.Length; }
                catch (PhysicsException) { failed++; }
                if (i > 0) durations.Add(watch.Elapsed.TotalMilliseconds);
            }
            durations.Sort();
            results.Add(new { Rings = bands ? search.Duration <= 15 ? 3 : 6 : count, Layers = bands ? (int?)count : null,
                MedianMs = durations[durations.Count / 2], P95Ms = durations[^1],
                Events = events, PhysicsRejections = failed });
        }
        if (options.Maybe("output") is { } benchmarkFile) StudioJson.Write(benchmarkFile, results);
        if (options.Maybe("dense-replay") is { } denseFile)
        {
            var sample = new SimulationSpec
            {
                Seed = 5000, Duration = 65, BallRadius = 0.041, Velocity = new(12.64, 0), MaximumSpeed = 30,
                MinimumSpeed = 0, Rings = Enumerable.Range(0, 5000)
                    .Select(i => new Ring(i, 9.0 + i * .14, .04, (i % 7 - 3) * .028, (i % 9 - 4) * .0004, .44))
                    .ToArray()
            };
            StudioJson.Write(denseFile, Physics.Run(sample, true, stop.Token));
        }
        Print(results);
        return 0;
    }

    if (command == "studio")
    {
        using var process = ExternalTool.Start(tools.Godot, tools.ProjectArguments, directory: tools.Root);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var cleanup = stop.Token.Register(() => ExternalTool.Stop(process));
        await process.WaitForExitAsync(stop.Token);
        Console.Write(await stdout);
        Console.Error.Write(await stderr);
        return process.ExitCode;
    }

    if (command == "stats")
    {
        if (options.Maybe("manifest") is { } manifest)
            PublicationLibrary.Store(manifest, StudioJson.Read<PublicationMetrics>(options.Required("input")));
        var comparison = PublicationLibrary.Compare(options.Get("library", "outputs"));
        if (options.Maybe("output") is { } target) StudioJson.Write(target, comparison);
        Print(comparison);
        return 0;
    }

    if (command is "demo" or "render" or "batch" or "resume")
    {
        var request = options.Maybe("job") is { } config
            ? StudioJson.Read<ProductionRequest>(config)
            : new ProductionRequest(options.Get("output", $"outputs/{command}"), search, video, visual,
                audio, musicSeed, style, options.Maybe("source"),
                options.Maybe("rights") is { } rights ? StudioJson.Read<MusicRights>(rights) : null,
                options.Double("offset", 0), options.Maybe("beats"), options.Maybe("replay"),
                command == "batch" ? options.Int("count", 10) : 1, options.Has("monetized"));
        var results = await production.RunAsync(request, new Progress<JobProgress>(status =>
            Console.Error.WriteLine($"[{status.Index}/{status.Total}] {status.Stage} · {status.Detail}")), stop.Token);
        Print(results.Select(result => new { result.Video, result.Seed, result.ReplayHash, result.Validation, result.RenderSeconds }));
        return results.Length == request.Count ? 0 : 4;
    }
    throw new ArgumentException($"Unknown command: {command}");
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Travail interrompu. Relancez la commande avec la même configuration pour reprendre.");
    return 130;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static void Print<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, new JsonSerializerOptions(StudioJson.Options)
    { WriteIndented = true }));

sealed class Arguments
{
    private readonly Dictionary<string, string?> values = new(StringComparer.OrdinalIgnoreCase);
    public Arguments(string[] list)
    {
        for (int i = 0; i < list.Length; i++)
        {
            if (!list[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Expected an option: {list[i]}");
            string key = list[i][2..];
            values.Add(key, i + 1 < list.Length && !list[i + 1].StartsWith("--", StringComparison.Ordinal) ? list[++i] : null);
        }
    }
    public bool Has(string key) => values.ContainsKey(key);
    public string? Maybe(string key) => values.TryGetValue(key, out string? value) ? value : null;
    public string Get(string key, string fallback) => Maybe(key) ?? fallback;
    public string Required(string key) => Maybe(key) ?? throw new ArgumentException($"Missing --{key}.");
    public int Int(string key, int fallback) => Maybe(key) is { } value ? int.Parse(value, CultureInfo.InvariantCulture) : fallback;
    public ulong Ulong(string key, ulong fallback) => Maybe(key) is { } value ? ulong.Parse(value, CultureInfo.InvariantCulture) : fallback;
    public double Double(string key, double fallback) => Maybe(key) is { } value ? double.Parse(value, CultureInfo.InvariantCulture) : fallback;
    public T Enum<T>(string key, T fallback) where T : struct, Enum =>
        Maybe(key) is { } value ? System.Enum.Parse<T>(value, true) : fallback;
}
