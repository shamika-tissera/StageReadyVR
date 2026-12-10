using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace StageReady.EditorTools
{
    /// <summary>
    /// Copies the Unity project (without the machine-specific Library/Temp/Logs/obj folders) to an external drive,
    /// on a background thread so the editor stays responsive. Progress goes to StageReady.copy-progress.txt.
    /// </summary>
    public static class SRCopyToDrive
    {
        static readonly string[] s_Skip = { "Library", "Temp", "Logs", "obj", ".vs", "_sync" };
        static string Root => Directory.GetParent(Application.dataPath).FullName;
        static string ProgressPath => Path.Combine(Root, "StageReady.copy-progress.txt");

        public static string Drives()
        {
            var sb = new StringBuilder();
            foreach (var d in DriveInfo.GetDrives())
            {
                try { sb.AppendLine($"{d.Name} type={d.DriveType} ready={d.IsReady} label={(d.IsReady ? d.VolumeLabel : "")} free={(d.IsReady ? d.AvailableFreeSpace / 1e9 : 0):F1}GB total={(d.IsReady ? d.TotalSize / 1e9 : 0):F1}GB fs={(d.IsReady ? d.DriveFormat : "")}"); }
                catch (Exception e) { sb.AppendLine(d.Name + " " + e.Message); }
            }
            long size = 0; int files = 0;
            foreach (var f in Enumerate(Root)) { size += new FileInfo(f).Length; files++; }
            sb.AppendLine($"Project to copy: {files} files, {size / 1e9:F2} GB (excluding Library/Temp/Logs)");
            return sb.ToString();
        }

        static System.Collections.Generic.IEnumerable<string> Enumerate(string dir)
        {
            foreach (var f in Directory.GetFiles(dir)) yield return f;
            foreach (var d in Directory.GetDirectories(dir))
            {
                string n = Path.GetFileName(d);
                if (dir == Root && s_Skip.Contains(n)) continue;
                foreach (var f in Enumerate(d)) yield return f;
            }
        }

        static DriveInfo Target()
        {
            string sys = Path.GetPathRoot(Environment.SystemDirectory).ToUpperInvariant();
            return DriveInfo.GetDrives().Where(d => d.IsReady && d.Name.ToUpperInvariant() != sys
                    && (d.DriveType == DriveType.Removable || d.DriveType == DriveType.Fixed))
                .OrderByDescending(d => d.DriveType == DriveType.Removable).ThenByDescending(d => d.AvailableFreeSpace)
                .FirstOrDefault();
        }

        public static string CopyProject()
        {
            var drive = Target();
            if (drive == null) return "No external drive found.\n" + Drives();
            string dest = Path.Combine(drive.RootDirectory.FullName, "StageReady");
            string root = Root;
            var t = new Thread(() =>
            {
                int n = 0, err = 0; long bytes = 0; var errs = new StringBuilder();
                try
                {
                    var files = Enumerate(root).ToList();
                    long total = files.Sum(f => new FileInfo(f).Length);
                    var last = DateTime.MinValue;
                    foreach (var f in files)
                    {
                        string rel = f.Substring(root.Length).TrimStart('\\', '/');
                        string to = Path.Combine(dest, rel);
                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(to));
                            var fi = new FileInfo(f);
                            var ti = new FileInfo(to);
                            if (!ti.Exists || ti.Length != fi.Length || ti.LastWriteTimeUtc < fi.LastWriteTimeUtc)
                                File.Copy(f, to, true);
                            bytes += fi.Length;
                        }
                        catch (Exception e) { err++; if (err < 30) errs.AppendLine(rel + ": " + e.Message); }
                        n++;
                        if ((DateTime.Now - last).TotalSeconds > 2)
                        {
                            last = DateTime.Now;
                            File.WriteAllText(ProgressPathFor(root), $"RUNNING {n}/{files.Count} files, {bytes / 1e9:F2}/{total / 1e9:F2} GB -> {dest}\n");
                        }
                    }
                    File.WriteAllText(ProgressPathFor(root), $"DONE {n} files, {bytes / 1e9:F2} GB -> {dest}, errors={err}\n{errs}");
                }
                catch (Exception e) { File.WriteAllText(ProgressPathFor(root), $"FAILED after {n} files: {e}\n{errs}"); }
            }) { IsBackground = true };
            t.Start();
            return $"Started copy to {dest} (drive {drive.Name} '{drive.VolumeLabel}', {drive.DriveType}, free {drive.AvailableFreeSpace / 1e9:F1} GB)";
        }

        public static string Verify()
        {
            string dest = @"D:\StageReady"; int ok = 0, bad = 0; long b = 0; var sb = new StringBuilder();
            foreach (var f in Enumerate(Root))
            {
                string rel = f.Substring(Root.Length).TrimStart('\\', '/');
                var t = new FileInfo(Path.Combine(dest, rel));
                if (t.Exists && t.Length == new FileInfo(f).Length) { ok++; b += t.Length; }
                else { bad++; if (bad < 20) sb.AppendLine("MISSING/DIFF " + rel); }
            }
            var top = string.Join(", ", Directory.GetFileSystemEntries(dest).Select(Path.GetFileName));
            var created = Directory.GetCreationTime(dest);
            return $"ok={ok} bad={bad} {b / 1e9:F2} GB on D:, folder created {created}\nTop level: {top}\n{sb}";
        }

        public static string Eject()
        {
            var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                "-NoProfile -Command \"$d=(New-Object -ComObject Shell.Application).Namespace(17).ParseName('D:\\'); if($d){ $d.Verbs() | % { $_.Name }; $d.InvokeVerb('Eject') }; Start-Sleep 4; if(Test-Path D:\\){'STILL MOUNTED'}else{'EJECTED'}\"")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit(20000);
                return o;
            }
        }

        static string ProgressPathFor(string root) => Path.Combine(root, "StageReady.copy-progress.txt");
    }
}
