using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Versions;

namespace PakForge.Services;

public sealed class StaticMappingResult
{
    public required string OutputPath { get; init; }
    public required long FileSizeBytes { get; init; }
    public required string EngineVersionLabel { get; init; }
    public required IReadOnlyList<string> Diagnostics { get; init; }
}

/// <summary>
/// Generates Unreal Engine .usmap mapping files statically from Win64 Shipping executables
/// using the native UsmapGen engine bundled in CUE4Parse-Natives.dll (no game launch or injection).
/// </summary>
public static class StaticMappingService
{
    private const string NativesLibraryName = "CUE4Parse-Natives";

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ReportDiagnosticDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string message);

    [DllImport(NativesLibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern unsafe bool nGenerateUsmapFromMemory(
        byte* bytes,
        nuint size,
        string output,
        byte compression,
        ReportDiagnosticDelegate report);

    [DllImport(NativesLibraryName, ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool IsFeatureAvailable([MarshalAs(UnmanagedType.LPUTF8Str)] string feature);

    public static string GetDefaultMappingsDirectory()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "PakForge", "Mappings");
    }

    public static bool IsAvailable()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            return IsFeatureAvailable("UsmapGen");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    public static Task<StaticMappingResult> GenerateAsync(
        string executablePath,
        string outputDirectory,
        EGame game,
        EUsmapCompressionMethod compression,
        string? gameDisplayName = null,
        Action<string>? onDiagnostic = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => Generate(executablePath, outputDirectory, game, compression, gameDisplayName, onDiagnostic, ct), ct);
    }

    public static StaticMappingResult Generate(
        string executablePath,
        string outputDirectory,
        EGame game,
        EUsmapCompressionMethod compression,
        string? gameDisplayName = null,
        Action<string>? onDiagnostic = null,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Static mapping generation is only supported on Windows.");
        if (game != default && game < EGame.GAME_UE4_18)
            throw new NotSupportedException("Static mapping generation requires Unreal Engine 4.18 or later.");
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            throw new FileNotFoundException("Game executable was not found.", executablePath);
        if (!IsAvailable())
            throw new InvalidOperationException("CUE4Parse-Natives.dll with UsmapGen support is not available.");

        string targetDir = Directory.CreateDirectory(string.IsNullOrWhiteSpace(outputDirectory)
            ? GetDefaultMappingsDirectory()
            : outputDirectory).FullName;

        string pendingOutput = Path.Combine(targetDir, $"{Guid.NewGuid():N}.usmap");
        var diagnostics = new List<string>();

        void CaptureDiagnostic(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            diagnostics.Add(message);
            onDiagnostic?.Invoke(message);
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            CaptureDiagnostic($"Mapping '{Path.GetFileName(executablePath)}' into memory...");

            using var file = File.OpenRead(executablePath);
            long size = file.Length;
            if (size <= 0)
                throw new InvalidOperationException($"Executable '{executablePath}' is empty.");

            bool generated;
            // Pin delegate for the duration of the native call
            ReportDiagnosticDelegate reportCb = CaptureDiagnostic;
            using (var mapping = MemoryMappedFile.CreateFromFile(file, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: true))
            using (var view = mapping.CreateViewAccessor(0, size, MemoryMappedFileAccess.Read))
            {
                unsafe
                {
                    var handle = view.SafeMemoryMappedViewHandle;
                    byte* bytes = null;
                    handle.AcquirePointer(ref bytes);
                    try
                    {
                        generated = nGenerateUsmapFromMemory(bytes + view.PointerOffset, (nuint)size, pendingOutput, (byte)compression, reportCb);
                    }
                    finally
                    {
                        handle.ReleasePointer();
                    }
                }
            }
            GC.KeepAlive(reportCb);

            ct.ThrowIfCancellationRequested();

            if (!generated || !File.Exists(pendingOutput))
                throw new InvalidOperationException("UsmapGen could not extract reflection mappings from this executable (it may be packed, obfuscated, or an unsupported engine build).");

            int major = (int)game >> 24;
            int minor = ((int)game >> 16) & 0xFF;
            if (major < 4) { major = 5; minor = 0; }

            try
            {
                using var stream = File.OpenRead(pendingOutput);
                var parsed = new UsmapParser(stream, comparer: StringComparer.Ordinal);
                if (parsed.EngineVersion is { } ev)
                {
                    major = ev.Major;
                    minor = ev.Minor;
                }
            }
            catch
            {
                // Keep profile EGame version if header version is omitted
            }

            string fileName = BuildOutputFileName(major, minor, gameDisplayName, executablePath, compression, DateTime.Today);
            string finalPath = Path.Combine(targetDir, fileName);
            File.Move(pendingOutput, finalPath, overwrite: true);

            long outSize = new FileInfo(finalPath).Length;
            CaptureDiagnostic($"Saved '{fileName}' ({outSize:N0} bytes).");

            return new StaticMappingResult
            {
                OutputPath = finalPath,
                FileSizeBytes = outSize,
                EngineVersionLabel = $"UE {major}.{minor}",
                Diagnostics = diagnostics
            };
        }
        finally
        {
            try
            {
                if (File.Exists(pendingOutput))
                    File.Delete(pendingOutput);
            }
            catch
            {
                // Ignore temp cleanup failure
            }
        }
    }

    public static string BuildOutputFileName(
        int major,
        int minor,
        string? gameDisplayName,
        string executablePath,
        EUsmapCompressionMethod compression,
        DateTime date)
    {
        string? sanitized = string.IsNullOrWhiteSpace(gameDisplayName)
            ? null
            : string.Join("_", gameDisplayName.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

        if (string.IsNullOrWhiteSpace(sanitized) || sanitized.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
            sanitized = Path.GetFileNameWithoutExtension(executablePath);

        sanitized = sanitized.Replace(' ', '_');
        string suffix = compression == EUsmapCompressionMethod.None ? string.Empty : $"_{compression}";
        return FormattableString.Invariant($"{major}{minor:D2}_{sanitized}_{date:dd-MM-yyyy}{suffix}.usmap");
    }

    /// <summary>
    /// Walks up from a Paks/Content directory (or scans child project folders) to locate the game's
    /// Win64 Shipping executable under Binaries/Win64.
    /// </summary>
    public static string? TryFindShippingExe(string? archiveDirectory)
    {
        if (string.IsNullOrWhiteSpace(archiveDirectory) || !Directory.Exists(archiveDirectory))
            return null;

        var archive = new DirectoryInfo(archiveDirectory);
        for (var dir = archive; dir != null; dir = dir.Parent)
        {
            if (SearchProjectBinaries(dir) is { } found)
                return found;
        }

        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
        string? match = null;
        foreach (var project in FindChildProjects(archive, options, depth: 0))
        {
            if (SearchProjectBinaries(project) is not { } found)
                continue;
            if (match != null)
                return null; // Ambiguous multiple executables
            match = found;
        }

        return match;
    }

    private static IEnumerable<DirectoryInfo> FindChildProjects(DirectoryInfo directory, EnumerationOptions options, int depth)
    {
        if (depth > 3) yield break;

        IEnumerable<DirectoryInfo> children;
        try
        {
            children = directory.EnumerateDirectories("*", options);
        }
        catch
        {
            yield break;
        }

        foreach (var child in children)
        {
            if (child.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase))
                continue;

            if (Directory.Exists(Path.Combine(child.FullName, "Content", "Paks")))
            {
                yield return child;
                continue;
            }

            foreach (var nested in FindChildProjects(child, options, depth + 1))
                yield return nested;
        }
    }

    private static string? SearchProjectBinaries(DirectoryInfo project)
    {
        string binaries = Path.Combine(project.FullName, "Binaries", "Win64");
        if (!Directory.Exists(binaries))
            return null;

        string preferred = Path.Combine(binaries, $"{project.Name}-Win64-Shipping.exe");
        if (File.Exists(preferred))
            return preferred;

        string direct = Path.Combine(binaries, $"{project.Name}.exe");
        if (File.Exists(direct))
            return direct;

        try
        {
            using var candidates = Directory.EnumerateFiles(binaries, "*-Shipping.exe").GetEnumerator();
            if (!candidates.MoveNext())
                return null;

            string first = candidates.Current;
            return candidates.MoveNext() ? null : first;
        }
        catch
        {
            return null;
        }
    }
}
