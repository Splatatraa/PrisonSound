using System.Diagnostics;

namespace SoundPrison.Pipeline;

public sealed record Toolchain(string Root, string Ffmpeg, string Ffprobe, string Godot)
{
    public string GodotProject => Path.Combine(Root, "src", "SoundPrison.Studio");
    public bool Packaged => File.Exists(Path.Combine(Root, "Sound Prison Studio.exe"));
    public string[] ProjectArguments => Packaged ? [] : ["--path", GodotProject];

    public static Toolchain Locate(string? root = null)
    {
        root ??= FindRoot();
        string application = Path.Combine(root, "Sound Prison Studio.exe");
        return new(root,
            Find(root, "FFMPEG", "ffmpeg.exe", "ffmpeg"),
            Find(root, "FFPROBE", "ffprobe.exe", "ffmpeg"),
            File.Exists(application) ? application : Find(root, "GODOT", "*mono*console.exe", "godot"));
    }

    private static string FindRoot()
    {
        var configured = Environment.GetEnvironmentVariable("SOUND_PRISON_ROOT");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "Sound Prison Studio.exe")) ||
                    File.Exists(Path.Combine(directory.FullName, "global.json")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "src", "SoundPrison.Studio")))
                    return directory.FullName;
        return Environment.CurrentDirectory;
    }

    private static string Find(string root, string variable, string program, string folder)
    {
        string? configured = Environment.GetEnvironmentVariable($"SOUND_PRISON_{variable}");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;
        var packaged = Path.Combine(root, "tools", program);
        if (File.Exists(packaged))
            return packaged;
        string local = Path.Combine(root, ".tools", folder);
        if (Directory.Exists(local))
        {
            string? found = Directory.EnumerateFiles(local, program, SearchOption.AllDirectories).Order().FirstOrDefault();
            if (found is not null)
                return found;
        }
        return folder == "godot" ? "godot.exe" : program;
    }
}

public record ToolOutput(string StandardOutput, string StandardError);

public static class ExternalTool
{
    public static Process Start(string executable, IEnumerable<string> arguments, bool input = false, string? directory = null)
    {
        var config = new ProcessStartInfo(executable)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = input, WorkingDirectory = directory ?? Environment.CurrentDirectory
        };
        foreach (string argument in arguments)
            config.ArgumentList.Add(argument);
        return Process.Start(config) ?? throw new InvalidOperationException($"Could not start {executable}.");
    }

    public static async Task<ToolOutput> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken cancellation = default, string? directory = null)
    {
        using var process = Start(executable, arguments, directory: directory);
        using var cleanup = cancellation.Register(() => Stop(process));
        var stdout = process.StandardOutput.ReadToEndAsync(cancellation);
        var stderr = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        var lines = await stderr;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(executable)} exited with {process.ExitCode}.{Environment.NewLine}{lines[^Math.Min(lines.Length, 6500)..]}");
        return new(await stdout, lines);
    }

    public static void Stop(Process process)
    {
        try { if (!process.HasExited) process.Kill(true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
