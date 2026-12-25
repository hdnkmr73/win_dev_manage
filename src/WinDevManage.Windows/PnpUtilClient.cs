using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using WinDevManage.Core;

namespace WinDevManage.Windows;

public sealed class PnpUtilClient
{
    public static string ExecutablePath =>
        Path.Combine(Environment.SystemDirectory, "pnputil.exe");

    public PnpUtilResult Run(params string[] args)
    {
        if (ForbiddenPnpUtil.ContainsForbidden(args))
        {
            throw new InvalidOperationException("禁止された PnPUtil オプションが含まれている");
        }

        var psi = new ProcessStartInfo
        {
            FileName = ExecutablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.Default,
            StandardErrorEncoding = Encoding.Default
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("pnputil を起動できない");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return new PnpUtilResult(process.ExitCode, stdout, stderr);
    }

    public (bool Ok, List<PackageFileRecord> Files, string? Error) EnumerateDriverFiles()
    {
        var result = Run("/enum-drivers", "/files");
        if (result.ExitCode != 0)
        {
            return (false, [], result.StdErr + result.StdOut);
        }

        if (!PnpUtilOutputParser.TryParseDriverFiles(result.StdOut, out var parsed, out var error))
        {
            return (false, [], error);
        }

        var files = new List<PackageFileRecord>();
        foreach (var (inf, path) in parsed)
        {
            if (!File.Exists(path))
            {
                files.Add(new PackageFileRecord
                {
                    PublishedInf = inf,
                    Path = path,
                    LogicalSize = 0,
                    IsRegularFile = false
                });
                continue;
            }

            var info = new FileInfo(path);
            var (volume, fileId) = TryFileId(path);
            files.Add(new PackageFileRecord
            {
                PublishedInf = inf,
                Path = path,
                LogicalSize = info.Length,
                VolumeSerial = volume,
                FileId = fileId,
                IsRegularFile = info.Exists && !info.Attributes.HasFlag(FileAttributes.Directory)
            });
        }

        return (true, files, null);
    }

    public static long GetFreeBytes(string path)
    {
        if (!NativeMethods.GetDiskFreeSpaceExW(path, out var free, out _, out _))
        {
            return -1;
        }

        return (long)free;
    }

    public static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static (ulong? Volume, string? FileId) TryFileId(string path)
    {
        const uint genericRead = 0x80000000;
        const uint share = 0x00000001 | 0x00000002 | 0x00000004;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000;
        var handle = NativeMethods.CreateFileW(path, genericRead, share, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle == NativeMethods.InvalidHandleValue)
        {
            return (null, null);
        }

        try
        {
            var size = (uint)Marshal.SizeOf<NativeMethods.FileIdInfoStruct>();
            if (!NativeMethods.GetFileInformationByHandleEx(handle, NativeMethods.FileIdInfo, out var info, size))
            {
                return (null, null);
            }

            return (info.VolumeSerialNumber, $"{info.FileId.High:X16}{info.FileId.Low:X16}");
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}

public sealed record PnpUtilResult(int ExitCode, string StdOut, string StdErr);
