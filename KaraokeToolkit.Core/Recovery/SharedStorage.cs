using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace KaraokeToolkit.Core.Recovery;

/// <summary>Use the server path for both reservations and persisted media paths.</summary>
public static class SharedStorage
{
    internal const string DirectoryName = ".karaoke-job-shared";

    public static string FullPath(string path)
    {
        string full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || full.StartsWith(@"\\", StringComparison.Ordinal)) return full;
        string drive = full[..2];
        if (GetDriveTypeW(full[..3]) != 4) return full; // DRIVE_REMOTE
        int length = 512;
        var remote = new StringBuilder(length);
        int error = WNetGetConnectionW(drive, remote, ref length);
        if (error == 234) // ERROR_MORE_DATA
        {
            remote = new StringBuilder(length);
            error = WNetGetConnectionW(drive, remote, ref length);
        }
        if (error != 0 || !remote.ToString().StartsWith(@"\\", StringComparison.Ordinal))
            throw new IOException($"Cannot resolve mapped drive {drive} to a network share.", new Win32Exception(error));
        return ResolveMapping(full, remote.ToString());
    }

    internal static string ResolveMapping(string full, string remote) =>
        Path.GetFullPath(Path.Combine(remote, full[3..]));

    // Windows can reject attribute probes on a bare UNC share. Its children
    // are filesystem entries and must still pass every link check.
    internal static bool IsShareRoot(string path) => OperatingSystem.IsWindows() &&
        path.StartsWith(@"\\", StringComparison.Ordinal) && path == Path.GetPathRoot(path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetDriveTypeW(string root);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int WNetGetConnectionW(string localName, StringBuilder remoteName, ref int length);

    // UNC clients agree on the share root even when a drive maps a subfolder.
    // A mounted filesystem can opt in by provisioning the reserved directory.
    internal static string? Root(string folder)
    {
        if (OperatingSystem.IsWindows() && folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            if (folder.StartsWith(@"\\?\", StringComparison.Ordinal) || folder.StartsWith(@"\\.\", StringComparison.Ordinal))
                throw new IOException("Use a standard drive or UNC path for shared operations.");
            return Path.GetPathRoot(folder)!;
        }
        for (string? current = folder; current != null; current = Path.GetDirectoryName(current))
        {
            string marker = Path.Combine(current, DirectoryName);
            if (Directory.Exists(marker))
            {
                RunSession.CheckPlainPath(marker);
                return current;
            }
        }
        return null;
    }

    internal static FileStream Acquire(string root, string folder, string purpose, bool shared, bool readOnly)
    {
        string directory = Path.Combine(root, DirectoryName);
        RunSession.CheckPlainPath(directory);
        if (!readOnly) Directory.CreateDirectory(directory);
        string relative = Path.GetRelativePath(root, folder);
        if (OperatingSystem.IsWindows()) relative = relative.ToUpperInvariant();
        string key = RecoveryFingerprint.HashBytes(Encoding.UTF8.GetBytes(purpose + ":" + relative));
        if (OperatingSystem.IsWindows())
        {
            // One byte per reservation. LockFileEx permits shared ancestor locks,
            // exclusive roots and read-only handles without creating per-track files.
            string table = Path.Combine(directory, "leases");
            if (RunSession.CheckPlainEntry(table) == null)
            {
                if (readOnly)
                    throw new IOException($"Shared locking is not initialized. Create the empty file '{table}' before read-only use.");
                if (Directory.EnumerateFiles(directory, "*.lock").Any())
                    throw new IOException("This library uses Unix share locks. Access it through a matching client.");
                using var create = new FileStream(table, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            return new RangeLease(table, Convert.ToInt64(key[..15], 16), shared);
        }
        string file = Path.Combine(directory, key + ".lock");
        if (File.Exists(Path.Combine(directory, "leases")))
            throw new IOException("This library uses Windows share locks. Access it through a Windows client.");
        RunSession.CheckPlainEntry(file);
        return new FileStream(file, readOnly ? FileMode.Open : FileMode.OpenOrCreate,
            readOnly ? FileAccess.Read : FileAccess.ReadWrite, shared ? FileShare.ReadWrite : FileShare.None);
    }

    [SupportedOSPlatform("windows")]
    private sealed class RangeLease : FileStream
    {
        private NativeOverlapped range;
        private bool held;

        internal RangeLease(string path, long offset, bool shared)
            : base(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
        {
            range.OffsetLow = (int)offset;
            range.OffsetHigh = (int)(offset >> 32);
            const int failImmediately = 1, exclusive = 2;
            held = LockFileEx(SafeFileHandle, failImmediately | (shared ? 0 : exclusive), 0, 1, 0, ref range);
            if (held) return;
            int error = Marshal.GetLastPInvokeError();
            Dispose();
            throw new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && held)
            {
                held = false;
                UnlockFileEx(SafeFileHandle, 0, 1, 0, ref range);
            }
            base.Dispose(disposing);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool LockFileEx(SafeFileHandle file, int flags, int reserved, int low, int high, ref NativeOverlapped range);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool UnlockFileEx(SafeFileHandle file, int reserved, int low, int high, ref NativeOverlapped range);
    }
}
