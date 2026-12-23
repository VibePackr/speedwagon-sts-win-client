using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace SpeedwagonSts.Client.Core.Local;

internal static class MacEngines
{
    // Pin each arm64 release together with its digest. Updating a Windows
    // build number must not invalidate downloads on a Mac.
    const string CrispBuild = "v0.8.61";
    const string LlamaBuild = "b13589";

    public static readonly EngineComponent CrispAsr = new($"CrispASR {CrispBuild} (arm64)",
        $"https://github.com/CrispStrobe/CrispASR/releases/download/{CrispBuild}/crispasr-macos-arm64.tar.gz",
        Path.Combine(LocalEngineCatalog.EnginesDir, $"crispasr-{CrispBuild}", "crispasr"), 20_000_000)
        { Sha256 = "d01952d298a0e9f865b0bb73fb83996acc9e54119445e6582405fdc6068f3e5e" };

    public static readonly EngineComponent Llama = new($"llama.cpp {LlamaBuild} (arm64)",
        $"https://github.com/ggml-org/llama.cpp/releases/download/{LlamaBuild}/llama-{LlamaBuild}-bin-macos-arm64.tar.gz",
        Path.Combine(LocalEngineCatalog.EnginesDir, $"llama-{LlamaBuild}", "llama-server"), 18_000_000)
        { Sha256 = "333f031154906af5e36eaab3474e3fdd9bf91a001b90e8a09075f2bf037f94b3" };

    public static void Extract(string archive, string executable, string digest)
    {
        using var file = File.OpenRead(archive);
        if (!Convert.ToHexString(SHA256.HashData(file)).Equals(digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"SHA-256 mismatch · {Path.GetFileName(archive)}");
        file.Position = 0;
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        var target = Path.GetDirectoryName(executable)!;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var stage = Directory.CreateDirectory(target + "." + Guid.NewGuid().ToString("N"));
        try
        {
            // Keep dylib symlinks and executable permissions. Only verified release archives reach here.
            TarFile.ExtractToDirectory(gzip, stage.FullName, false);
            var root = stage.GetDirectories().Single();
            if (!File.Exists(Path.Combine(root.FullName, Path.GetFileName(executable))))
                throw new InvalidDataException(Path.GetFileName(executable));
            // Only a folder without its executable is reinstalled. Move cannot replace what is left of it.
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.Move(root.FullName, target);
        }
        finally { stage.Delete(true); }
    }

    // A private stdin pipe closes even on an app crash. The supervisor reaps only its own child.
    public static void Supervise(ProcessStartInfo info)
    {
        info.Arguments = $"--supervise \"{info.FileName}\" {info.Arguments}";
        info.FileName = Environment.ProcessPath!;
        info.RedirectStandardInput = true;
    }

    public static async Task<int> RunChild(string[] args)
    {
        if (args[1] != LocalEngineCatalog.CrispAsrExe && args[1] != LocalEngineCatalog.LlamaServerExe &&
            !(args[1] == BoardServer.TunnelExe && args.Length == 8 && args[2] == "tunnel" && args[3] == "--no-autoupdate" &&
              args[4] == "--url" && args[6] == "--http-host-header" && args[5] == "http://" + args[7] &&
              args[7].StartsWith("127.0.0.1:") && ushort.TryParse(args[7][10..], out _)))
            throw new ArgumentException("Unexpected engine path.");
        var info = new ProcessStartInfo(args[1]) { RedirectStandardInput = true };
        foreach (var arg in args.Skip(2)) info.ArgumentList.Add(arg);
        using var child = Process.Start(info)!;
        child.StandardInput.Close();
        var exited = child.WaitForExitAsync();
        var closed = Task.Run(() => Console.OpenStandardInput().ReadByte());
        if (await Task.WhenAny(exited, closed) == closed && !child.HasExited) child.Kill();
        await exited;
        return child.ExitCode;
    }
}
