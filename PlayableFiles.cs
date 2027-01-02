using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace SLMDesktopConnector;

static class PlayableFiles
{
    public static string NativeFormat(string format) => format.ToLowerInvariant() switch
    {
        "nsz" => "nsp",
        "xcz" => "xci",
        "nsp" => "nsp",
        "xci" => "xci",
        "nup" => "nup",
        "nx" => "nx",
        _ => throw new InvalidDataException("Unsupported game format.")
    };

    // The downloaded file is temporary. Nothing is installed into Ryujinx here.
    public static async Task SaveAsync(string downloaded, string target, string format,
        Action<string> status, CancellationToken ct, string? emulatorPath = null)
    {
        ct.ThrowIfCancellationRequested();
        format = format.ToLowerInvariant();
        if (format is "nsp" or "xci" or "nup" or "nx")
        {
            File.Move(downloaded, target, false);
            return;
        }
        string executable = Path.Combine(AppContext.BaseDirectory, "tools", "python-runtime", "python.exe");
        if (!File.Exists(executable))
            throw new FileNotFoundException("The private NSZ runtime is missing. Run build.ps1 -Launch to provision it.", executable);
        string work = Path.Combine(Path.GetDirectoryName(target)!, ".convert-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(work, "output");
        Directory.CreateDirectory(output);
        try
        {
            string input = Path.Combine(work, "input." + format);
            File.Move(downloaded, input);
            var info = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = work
            };
            string? emulatorDirectory = string.IsNullOrWhiteSpace(emulatorPath) ? null : Path.GetDirectoryName(Path.GetFullPath(emulatorPath));
            string? keys = new[] {
                emulatorDirectory == null ? "" : Path.Combine(emulatorDirectory, "portable", "system", "prod.keys"),
                emulatorDirectory == null ? "" : Path.Combine(emulatorDirectory, "system", "prod.keys"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ryujinx", "system", "prod.keys"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".switch", "prod.keys")
            }.FirstOrDefault(File.Exists);
            info.ArgumentList.Add("-I");
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("import sys, nsz; sys.exit(nsz.main())");
            if (keys != null) { info.ArgumentList.Add("--keys"); info.ArgumentList.Add(keys); }
            info.ArgumentList.Add("--output"); info.ArgumentList.Add(output);
            info.ArgumentList.Add("-D"); info.ArgumentList.Add(input);
            using var process = Process.Start(info) ?? throw new IOException("Could not start the converter.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            status("Converting to " + NativeFormat(format).ToUpperInvariant() + "...");
            try { await process.WaitForExitAsync(ct); }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); }
                catch (InvalidOperationException) { }
                throw;
            }
            string[] outputText = await Task.WhenAll(stdout, stderr);
            string combinedOutput = string.Join(Environment.NewLine, outputText);
            string diagnostic = ConverterDiagnostic(combinedOutput);
            if (ConnectorRules.IsCorrupted(combinedOutput))
                throw new IOException("NSZ reported corrupted input. The converted file was discarded.");
            if (process.ExitCode != 0)
                throw new IOException($"NSZ Python runtime exited with code {process.ExitCode}. Runtime: {executable}. {diagnostic}");
            string[] results = Directory.GetFiles(output, "*." + NativeFormat(format), SearchOption.AllDirectories);
            if (results.Length != 1) throw new IOException($"NSZ converter produced {results.Length} output files. {diagnostic}");
            using (var stream = File.OpenRead(results[0]))
            {
                long offset = NativeFormat(format) == "xci" ? 0x100 : 0;
                if (stream.Length < offset + 4) throw new IOException("Converted file is incomplete.");
                stream.Position = offset;
                byte[] magic = new byte[4];
                stream.ReadExactly(magic);
                string expected = offset == 0 ? "PFS0" : "HEAD";
                if (Encoding.ASCII.GetString(magic) != expected)
                    throw new IOException("Converted file has an invalid header.");
            }
            ct.ThrowIfCancellationRequested();
            File.Move(results[0], target, false);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
    static string ConverterDiagnostic(string output)
    {
        // Converter logs can contain key material. Never show hexadecimal secrets.
        string cleaned = Regex.Replace(output, @"(?i)\b[0-9a-f]{16,}\b", "[redacted]");
        cleaned = Regex.Replace(cleaned, @"(?im)(key[^\r\n=]*=)\s*[^\r\n]+", "$1 [redacted]");
        var lines = cleaned.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var relevant = lines.Where(line => Regex.IsMatch(line,
            "error|exception|failed|not found|missing|denied|invalid|no such|cannot|unable", RegexOptions.IgnoreCase)).TakeLast(3).ToList();
        if (relevant.Count == 0) relevant = lines.TakeLast(2).ToList();
        string result = string.Join(" | ", relevant);
        if (result.Length > 450) result = result[..450] + "...";
        return result.Length == 0 ? "The converter provided no diagnostic output." : result;
    }

}
