using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Text.Json;
using SoundPrison.Audio;
using SoundPrison.Core;

namespace SoundPrison.Pipeline;

public record VisualSettings(string Theme = "violet", double Glow = 0.8, double Particles = 0.8,
    double Shake = 0.35, double RingWidth = 1, string Counter = "count", string Hook = "", bool SafeZone = false,
    double Zoom = 1, double Trail = 1, double MusicMotion = 1, string Typeface = "Bahnschrift", double Wave = 0.86);

public record VideoSettings(int Width = 1080, int Height = 1920, int Fps = 60,
    string Encoder = "libx264", string Capture = "pipe", string Renderer = "gl_compatibility")
{
    public int Frames(double duration)
    {
        double frames = duration * Fps;
        if (Width is < 128 or > 2160 || Height is < 128 or > 3840 || Width % 2 != 0 || Height % 2 != 0 ||
            Width * 16 != Height * 9 || Fps is not (24 or 30 or 60) || Math.Abs(frames - Math.Round(frames)) > 1e-8 ||
            Encoder is not ("libx264" or "h264_nvenc") || Capture is not ("pipe" or "png") ||
            Renderer is not ("gl_compatibility" or "forward_plus" or "mobile"))
            throw new ArgumentException("Select an even 9:16 resolution, a whole number of frames and a supported profile.");
        return (int)Math.Round(frames);
    }
}

public record RenderRequest(string Replay, string OutputDirectory, string? PipeName,
    VideoSettings Video, VisualSettings Visual, bool Captures = true, float[]? Bass = null);
public record ValidationResult(int Frames, double VideoSeconds, double AudioSeconds, int Width, int Height, int Fps,
    double Loudness, double TruePeak, int PcmSamples, bool AudioTimingValid);
public record ProductionRequest(string Output, SearchOptions Search, VideoSettings Video, VisualSettings Visual,
    AudioSettings Audio, ulong MusicSeed = 63, Style Style = Style.MelodicHouse,
    string? Source = null, MusicRights? SourceRights = null, double SourceOffset = 0,
    string? ManualBeats = null, string? Replay = null, int Count = 1, bool Monetized = false);
public record ExportManifest(int Version, DateTimeOffset Created, string Video, string ReplayHash,
    ulong Seed, ulong MusicSeed, MusicRights Music, Score? Score, VideoSettings Format, VisualSettings Visual,
    AudioSettings Audio, ValidationResult Validation, double SearchSeconds, double RenderSeconds,
    string Replay, string Master, string[] Captures, string Variant, string? Runtime = null,
    double SourceOffset = 0, int ReplayVersion = 1, int? Layers = null, SimulationEvent[]? Transitions = null);
public record JobProgress(string Stage, int Index, int Total, string Detail);

public sealed class Production(Toolchain tools)
{
    private static readonly CultureInfo Numeric = CultureInfo.InvariantCulture;

    public async Task<MusicTrack> GetMusicAsync(ProductionRequest request, string directory, CancellationToken cancellation)
    {
        if (request.Source is null)
        {
            var original = Music.Compose(request.MusicSeed, request.Search.Duration, request.Style);
            return request.ManualBeats is null ? original : original with
            { Marks = StudioJson.Read<MusicalMark[]>(request.ManualBeats).OrderBy(mark => mark.Time).ToArray() };
        }
        if (request.SourceOffset < 0 || !double.IsFinite(request.SourceOffset))
            throw new ArgumentException("Audio source offset must be finite and nonnegative.");
        var rights = request.SourceRights ?? new MusicRights(Path.GetFileNameWithoutExtension(request.Source),
            "Unknown", request.Source, "Unknown", null, null);
        if (request.Monetized && (rights.Monetization != true || rights.Modification != true ||
            string.IsNullOrWhiteSpace(rights.License) || rights.License is "Unknown" or "Inconnu"))
            throw new InvalidOperationException("The selected source needs documented modification and monetization permission for this job.");
        string raw = Path.Combine(directory, "import.f32");
        await ExternalTool.RunAsync(tools.Ffmpeg,
            ["-hide_banner", "-loglevel", "error", "-y", "-ss", Number(request.SourceOffset),
             "-i", request.Source, "-map", "0:a:0", "-t", Number(request.Search.Duration),
             "-f", "f32le", "-ac", "2", "-ar", "48000", raw], cancellation);
        var pcm = Music.ReadRawStereo(raw);
        File.Delete(raw);
        int frames = (int)Math.Round(request.Search.Duration * Music.SampleRate);
        if (pcm.Length < frames * 2)
            throw new InvalidDataException("Imported segment is shorter than the requested duration.");
        var found = BeatAnalysis.Analyze(pcm);
        var marks = request.ManualBeats is null ? found.Marks : StudioJson.Read<MusicalMark[]>(request.ManualBeats);
        return new(pcm, marks.OrderBy(mark => mark.Time).ToArray(), rights, found.Bpm);
    }

    public async Task<ExportManifest[]> RunAsync(ProductionRequest request,
        IProgress<JobProgress>? progress = null, CancellationToken cancellation = default)
    {
        if (request.Count is < 1 or > 100)
            throw new ArgumentException("A batch contains between 1 and 100 videos.");
        if (request.Count > 1 && request.Replay is not null)
            throw new ArgumentException("A fixed replay exports as one video.");
        if (request.Search.Variant == Variant.Cavern && request.Search.Duration == 60 && request.Source is null)
            throw new ArgumentException("Importez le titre retenu pour réaliser la vidéo Caverne de 60 secondes.");
        if (request.Search.ReleaseAt is { } release && (!double.IsFinite(release) || release <= 0 ||
            release >= request.Search.Duration || request.Search.Variant == Variant.Cavern && request.Search.Duration == 60 &&
            release is < 51 or > 53))
            throw new ArgumentException("Le repère du refrain doit être dans l’extrait, entre 51 et 53 s pour la vidéo d’une minute.");
        int frames = request.Video.Frames(request.Search.Duration);
        string directory = Path.GetFullPath(request.Output);
        Directory.CreateDirectory(directory);
        if (request.Source is not null)
            request = request with { Source = Path.GetFullPath(request.Source) };
        await using var jobLock = new FileStream(Path.Combine(directory, ".job.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        string jobPlan = Path.Combine(directory, "job.json");
        if (File.Exists(jobPlan) && StudioJson.Read<ProductionRequest>(jobPlan) is { } stored &&
            JsonSerializer.Serialize(stored, StudioJson.Options) != JsonSerializer.Serialize(request, StudioJson.Options))
            throw new InvalidOperationException("This output folder belongs to a different job. Choose a new folder.");
        StudioJson.Write(jobPlan, request);
        using var index = new LibraryIndex(Path.Combine(directory, "library.sqlite"));
        var exports = new List<ExportManifest>();
        var stream = new RandomStream(request.Search.Seed);
        for (int i = 1; i <= request.Count; i++)
        {
            var seed = request.Count == 1 ? request.Search.Seed : stream.Next();
            var item = request with
            {
                MusicSeed = request.Source is null && request.Count > 1 ? seed : request.MusicSeed,
                Search = request.Search with { Seed = seed },
                Visual = request.Count > 1 && request.Visual.Theme == "rotate" ?
                    request.Visual with { Theme = new[] { "violet", "night", "emerald", "obsidian" }[(i - 1) % 4] } : request.Visual
            };
            string prefix = request.Count == 1 ? "sound-prison" : $"sound-prison-{i:000}";
            var existing = Path.Combine(directory, prefix + ".json");
            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (File.Exists(existing))
                {
                    var completed = StudioJson.Read<ExportManifest>(existing);
                    if (File.Exists(completed.Video))
                    {
                        index.Set(prefix, "completed", completed.Video, existing);
                        exports.Add(completed);
                        continue;
                    }
                }
                CheckDisk(directory, item.Video, frames);
                var finished = await ExportOne(item, directory, prefix, index, i, progress, cancellation);
                exports.Add(finished);
            }
            catch (Exception error)
            {
                index.Set(prefix, cancellation.IsCancellationRequested ? "paused" : "failed", null, error.Message);
                StudioJson.Write(Path.Combine(directory, prefix + ".failure.json"),
                    new { Seed = seed, Message = error.Message, Time = DateTimeOffset.Now });
                if (cancellation.IsCancellationRequested || request.Count == 1)
                    throw;
                progress?.Report(new("échec", i, request.Count, error.Message));
            }
        }
        return exports.ToArray();
    }

    private async Task<ExportManifest> ExportOne(ProductionRequest request, string directory, string prefix,
        LibraryIndex index, int position, IProgress<JobProgress>? progress, CancellationToken cancellation)
    {
        void Stage(string status, string message)
        {
            index.Set(prefix, status, null, message);
            progress?.Report(new(status, position, request.Count, message));
        }
        string work = Path.Combine(directory, "work", prefix);
        Directory.CreateDirectory(work);
        Stage("audio", "Préparation du morceau et de sa timeline.");
        var song = await GetMusicAsync(request, work, cancellation);
        StudioJson.Write(Path.Combine(work, "music.json"), new { song.Rights, song.Marks, song.Bpm });
        Stage("recherche", $"{request.Search.Candidates} simulations candidates.");
        var searchWatch = Stopwatch.StartNew();
        Replay replay;
        Score? score = null;
        var replayFile = Path.Combine(directory, prefix + ".replay.json");
        if (File.Exists(replayFile))
            replay = StudioJson.Read<Replay>(replayFile);
        else if (request.Replay is not null)
            replay = StudioJson.Read<Replay>(request.Replay);
        else
        {
            var result = FindCandidates(request.Search, song.Marks, work, cancellation);
            var best = result.Selected.FirstOrDefault() ??
                throw new InvalidOperationException("Aucune simulation ne satisfait le preset. Consulter work/search.json.");
            replay = Physics.Run(best.Spec, true, cancellation);
            score = best.Score;
        }
        if (File.Exists(Path.Combine(work, "search.json")))
            score ??= StudioJson.Read<SearchReport>(Path.Combine(work, "search.json")).Selected
                .FirstOrDefault(item => item.Seed == replay.Spec.Seed)?.Score;
        if (replay.Spec.Duration != request.Search.Duration)
            throw new InvalidDataException("The replay is incompatible or has a different duration.");
        replay.Validate();
        if (replay.Spec.Variant == Variant.Cavern && replay.Spec.Duration == 60)
        {
            if (request.Source is null)
                throw new InvalidDataException("Importez le titre retenu pour réaliser la vidéo Caverne de 60 secondes.");
            replay = replay with { Spec = replay.Spec with { Music = song.Marks } };
            if (!Search.MatchesCavernEdit(replay, request.Search))
                throw new InvalidDataException("Le rejeu ne correspond pas au montage du morceau. Relancez la recherche avec ce fichier et le repère du refrain.");
        }
        StudioJson.Write(replayFile, replay);
        searchWatch.Stop();
        Stage("mixage", "Franchissements, automations et mise à niveau.");
        var source = Path.Combine(work, "mix.wav");
        Music.WriteWav(source, Mixer.Render(replay, song.Stereo, request.Audio, cancellation));
        var master = Path.Combine(directory, prefix + ".wav");
        int samples = checked((int)Math.Round(replay.Spec.Duration * Music.SampleRate));
        await NormalizeAsync(source, master, samples, cancellation);
        File.Delete(source);
        string final = Path.Combine(directory, prefix + ".mp4");
        string temp = Path.Combine(directory, prefix + ".partial.mp4");
        string shots = Path.Combine(directory, prefix + "-captures");
        Directory.CreateDirectory(shots);
        var watch = Stopwatch.StartNew();
        Stage("rendu", "Capture Godot à temps fixe et encodage H.264.");
        float[]? bass = replay.Spec.DisplayLayers is null ? null : BeatAnalysis.Analyze(song.Stereo).Bass;
        await CaptureAsync(replayFile, master, temp, shots, request, work, bass, cancellation);
        Stage("validation", "Décodage intégral, cadence et niveau sonore.");
        var validation = await ValidateAsync(temp, request.Video, replay.Spec.Duration, samples, cancellation);
        File.Move(temp, final, true);
        var manifest = new ExportManifest(1, DateTimeOffset.Now, final, replay.Hash(), replay.Spec.Seed,
            request.MusicSeed, song.Rights, score, request.Video, request.Visual, request.Audio, validation,
            searchWatch.Elapsed.TotalSeconds, watch.Elapsed.TotalSeconds, replayFile, master,
            Directory.EnumerateFiles(shots, "shot-*.png").Order().ToArray(), replay.Spec.Variant.ToString(),
            $".NET {Environment.Version} · Godot {ToolVersion(tools.Godot)} · FFmpeg {ToolVersion(tools.Ffmpeg)}",
            request.SourceOffset, replay.Version, replay.Spec.DisplayLayers, replay.Spec.DisplayLayers is null
                ? null : replay.Events.Where(item => item.Kind != EventKind.Impact).ToArray());
        var manifestPath = Path.Combine(directory, prefix + ".json");
        StudioJson.Write(manifestPath, manifest);
        index.Set(prefix, "completed", final, manifestPath);
        progress?.Report(new("terminé", position, request.Count, final));
        return manifest;
    }

    public static SearchReport FindCandidates(SearchOptions options, MusicalMark[] music, string work,
        CancellationToken cancellation = default)
    {
        var result = Search.Find(options, music, cancellation);
        StudioJson.Write(Path.Combine(work, "search-1.json"), result);
        var stream = new RandomStream(options.Seed);
        var tuning = options.Tuning ?? new PhysicsSettings();
        int maxAttempts = options.Variant switch
        {
            Variant.Bands => 1,
            Variant.Cavern => 2,
            _ => options.StrictTiming ? 3 : 2
        };
        for (int attempt = 2; result.Selected.Length == 0 && attempt <= maxAttempts; attempt++)
        {
            double width = attempt % 2 == 0 ? 1.10 : 0.94;
            var updated = options with
            {
                Seed = stream.Next(),
                Tuning = options.Variant == Variant.Cavern
                    ? tuning with { Rotation = tuning.Rotation <= 2.5 ? tuning.Rotation * 1.2 : tuning.Rotation * 0.84 }
                    : tuning with { Opening = Math.Clamp(tuning.Opening * width, 0.4, 2.0) }
            };
            result = Search.Find(updated, music, cancellation);
            StudioJson.Write(Path.Combine(work, $"search-{attempt}.json"), result);
        }
        StudioJson.Write(Path.Combine(work, "search.json"), result);
        return result;
    }

    public async Task NormalizeAsync(string input, string output, int samples, CancellationToken token)
    {
        const string target = "loudnorm=I=-14:TP=-1.60:LRA=11";
        var first = await ExternalTool.RunAsync(tools.Ffmpeg,
            ["-hide_banner", "-i", input, "-af", target + ":print_format=json", "-f", "null", "-"], token);
        using var stats = ParseLastJson(first.StandardError);
        string read(string name) => stats.RootElement.GetProperty(name).GetString()!;
        string filter = target + $":measured_I={read("input_i")}:measured_TP={read("input_tp")}" +
            $":measured_LRA={read("input_lra")}:measured_thresh={read("input_thresh")}:offset={read("target_offset")}:linear=true" +
            $",aresample=48000,apad,atrim=end_sample={samples}";
        await ExternalTool.RunAsync(tools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-i", input,
            "-af", filter, "-c:a", "pcm_f32le", output], token);
        var size = await Probe(output, ["-select_streams", "a:0", "-show_entries", "stream=duration_ts,sample_rate"], token);
        using (size)
        {
            var stream = size.RootElement.GetProperty("streams")[0];
            if (stream.GetProperty("duration_ts").GetInt64() != samples)
                throw new InvalidDataException("PCM master has an incorrect sample count.");
        }
    }

    private async Task CaptureAsync(string replay, string master, string destination, string shots,
        ProductionRequest request, string work, float[]? bass, CancellationToken token)
    {
        var format = request.Video;
        string renderFile = Path.Combine(work, "render.json");
        var args = new List<string>(tools.ProjectArguments);
        args.AddRange(["--rendering-method", format.Renderer, "--resolution", "360x640", "--position", "0,0",
            "--log-file", Path.Combine(work, "engine.log"),
            "--", "--render", renderFile]);
        if (format.Capture == "png")
        {
            StudioJson.Write(renderFile, new RenderRequest(replay, shots, null, format, request.Visual, Bass: bass));
            var output = await ExternalTool.RunAsync(tools.Godot, args, token, tools.Root);
            File.WriteAllText(Path.Combine(work, "godot.log"), output.StandardOutput + output.StandardError);
            await ExternalTool.RunAsync(tools.Ffmpeg, [
                "-hide_banner", "-loglevel", "error", "-y", "-framerate", format.Fps.ToString(Numeric),
                "-i", Path.Combine(shots, "frame-%06d.png"), "-i", master, .. Codec(format), destination], token);
            foreach (string frame in Directory.EnumerateFiles(shots, "frame-*.png"))
                File.Delete(frame);
            return;
        }

        string name = "sound-prison-" + Guid.NewGuid().ToString("N");
        StudioJson.Write(renderFile, new RenderRequest(replay, shots, name, format, request.Visual, Bass: bass));
        await using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 262144, 0);
        using var encoder = ExternalTool.Start(tools.Ffmpeg, [
            "-hide_banner", "-loglevel", "error", "-y", "-f", "rawvideo", "-pixel_format", "rgba",
            "-video_size", $"{format.Width}x{format.Height}", "-framerate", format.Fps.ToString(Numeric),
            "-i", "pipe:0", "-i", master, .. Codec(format), destination], true);
        using var cleanupEncoder = token.Register(() => ExternalTool.Stop(encoder));
        var encoderOut = encoder.StandardOutput.ReadToEndAsync(token);
        var encoderError = encoder.StandardError.ReadToEndAsync(token);
        using var godot = ExternalTool.Start(tools.Godot, args, directory: tools.Root);
        using var cleanupGodot = token.Register(() => ExternalTool.Stop(godot));
        var godotOut = godot.StandardOutput.ReadToEndAsync(token);
        var godotError = godot.StandardError.ReadToEndAsync(token);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(35));
            var connect = pipe.WaitForConnectionAsync(timeout.Token);
            if (await Task.WhenAny(connect, godot.WaitForExitAsync(token)) != connect)
                throw new InvalidOperationException($"Godot exited before capture: {await godotError}");
            await connect;
            await pipe.CopyToAsync(encoder.StandardInput.BaseStream, 262144, token);
            encoder.StandardInput.Close();
            await Task.WhenAll(godot.WaitForExitAsync(token), encoder.WaitForExitAsync(token));
            var diagnostic = (await godotOut) + (await godotError);
            File.WriteAllText(Path.Combine(work, "godot.log"), diagnostic);
            if (godot.ExitCode != 0 || encoder.ExitCode != 0)
                throw new InvalidOperationException($"Capture failed: Godot {godot.ExitCode}, FFmpeg {encoder.ExitCode}. {diagnostic} {await encoderError}");
            await encoderOut;
        }
        finally
        {
            ExternalTool.Stop(godot);
            ExternalTool.Stop(encoder);
        }
    }

    private static string[] Codec(VideoSettings format) =>
    [
        "-map", "0:v:0", "-map", "1:a:0", "-c:v", format.Encoder, "-profile:v", "high",
        .. (format.Encoder == "libx264" ? new[] { "-crf", "17", "-preset", "medium" } : ["-cq", "19", "-preset", "p5"]),
        "-filter:v", "scale=in_range=full:out_range=tv:out_color_matrix=bt709",
        "-pix_fmt", "yuv420p", "-color_range", "tv", "-colorspace", "bt709",
        "-color_trc", "bt709", "-color_primaries", "bt709", "-c:a", "aac", "-b:a", "256k",
        "-ar", "48000", "-ac", "2", "-movflags", "+faststart"
    ];

    public async Task<ValidationResult> ValidateAsync(string path, VideoSettings expected, double duration,
        int samples, CancellationToken token = default)
    {
        int expectedFrames = expected.Frames(duration);
        using var inspection = await Probe(path, ["-count_frames", "-show_streams", "-show_format"], token);
        var streams = inspection.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.Single(stream => stream.GetProperty("codec_type").GetString() == "video");
        var audio = streams.Single(stream => stream.GetProperty("codec_type").GetString() == "audio");
        int frames = (int)GetNumber(video, "nb_read_frames");
        int width = (int)GetNumber(video, "width"), height = (int)GetNumber(video, "height");
        double vdur = GetNumber(video, "duration"), adur = GetNumber(audio, "duration");
        var rate = video.GetProperty("avg_frame_rate").GetString()!.Split('/');
        double fps = double.Parse(rate[0], Numeric) / double.Parse(rate[1], Numeric);
        bool audioTiming = Math.Abs(adur - duration) <= 1024.0 / 48_000 &&
            Math.Abs(GetNumber(audio, "start_time") - GetNumber(video, "start_time")) <= 1.0 / fps;
        if (frames != expectedFrames || width != expected.Width || height != expected.Height ||
            Math.Abs(vdur - duration) > 0.0001 || fps != expected.Fps || !audioTiming ||
            video.GetProperty("codec_name").GetString() != "h264" || video.GetProperty("pix_fmt").GetString() != "yuv420p" ||
            audio.GetProperty("codec_name").GetString() != "aac" || GetNumber(audio, "sample_rate") != 48_000 ||
            GetNumber(audio, "channels") != 2)
            throw new InvalidDataException($"Export properties failed: {frames} frames, {width}x{height}, {fps} fps, video {vdur}s, audio {adur}s.");
        using (var packets = await Probe(path, ["-select_streams", "v:0", "-show_packets", "-show_entries", "packet=pts"], token))
        {
            long[] times = packets.RootElement.GetProperty("packets").EnumerateArray()
                .Select(packet => packet.GetProperty("pts").GetInt64()).Order().ToArray();
            if (times.Length != frames || times[0] != 0 || times.Length > 1 &&
                (times[1] <= times[0] || times.Zip(times.Skip(1), (a, b) => b - a).Distinct().Count() != 1))
                throw new InvalidDataException("La piste vidéo présente une cadence variable ou des images manquantes.");
        }
        var meter = await ExternalTool.RunAsync(tools.Ffmpeg, ["-hide_banner", "-xerror", "-i", path, "-map", "0:v",
            "-map", "0:a", "-af", "loudnorm=I=-14:TP=-1:LRA=11:print_format=json", "-f", "null", "-"], token);
        using var numbers = ParseLastJson(meter.StandardError);
        double loudness = GetNumber(numbers.RootElement, "input_i");
        double peak = GetNumber(numbers.RootElement, "input_tp");
        if (Math.Abs(loudness + 14) > 1 || peak > -1)
            throw new InvalidDataException($"Export loudness failed: {loudness:N2} LUFS, {peak:N2} dBTP.");
        return new(frames, vdur, adur, width, height, expected.Fps, loudness, peak, samples, audioTiming);
    }

    private async Task<JsonDocument> Probe(string path, string[] arguments, CancellationToken token)
    {
        var result = await ExternalTool.RunAsync(tools.Ffprobe,
            ["-v", "error", .. arguments, "-of", "json", path], token);
        return JsonDocument.Parse(result.StandardOutput);
    }

    private static JsonDocument ParseLastJson(string lines)
    {
        int first = lines.LastIndexOf('{'), last = lines.LastIndexOf('}');
        if (first < 0 || last < first)
            throw new InvalidDataException("FFmpeg did not return loudness measurements.");
        return JsonDocument.Parse(lines[first..(last + 1)]);
    }

    private static double GetNumber(JsonElement element, string name)
    {
        var node = element.GetProperty(name);
        return node.ValueKind == JsonValueKind.Number ? node.GetDouble() : double.Parse(node.GetString()!, Numeric);
    }

    private static string Number(double value) => value.ToString("0.#########", Numeric);
    private static string ToolVersion(string program)
    {
        if (!File.Exists(program))
            return Path.GetFileName(program);
        var metadata = FileVersionInfo.GetVersionInfo(program);
        return metadata.ProductVersion ?? Path.GetFileName(program);
    }

    private static void CheckDisk(string path, VideoSettings video, int frames)
    {
        var drive = new DriveInfo(Path.GetPathRoot(path)!);
        long minimum = video.Capture == "png" ? (long)(video.Width * (double)video.Height * frames * 4 * 1.25) :
            1024L * 1024 * 1024;
        if (drive.AvailableFreeSpace < minimum)
            throw new IOException("Espace disque insuffisant pour le profil de capture sélectionné.");
    }
}
