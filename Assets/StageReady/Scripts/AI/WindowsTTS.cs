using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// Text to speech with the voices built into Windows (System.Speech through PowerShell), fully offline.
    /// Returns WAV files that are loaded as AudioClips and played from the board member's head.
    /// </summary>
    public static class WindowsTTS
    {
        public struct Voice { public string name; public bool female; }

        static string s_Dir;
        static string Dir
        {
            get
            {
                if (s_Dir == null) { s_Dir = Path.Combine(Application.temporaryCachePath, "StageReadyTTS"); Directory.CreateDirectory(s_Dir); }
                return s_Dir;
            }
        }

        const string Script = @"param([string]$mode, [string]$inFile, [string]$outFile, [string]$voice, [int]$rate)
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
if ($mode -eq 'list') {
  $s.GetInstalledVoices() | Where-Object { $_.Enabled } | ForEach-Object { $_.VoiceInfo.Name + '|' + $_.VoiceInfo.Gender + '|' + $_.VoiceInfo.Culture }
} else {
  if ($voice) { try { $s.SelectVoice($voice) } catch {} }
  $s.Rate = $rate
  $s.SetOutputToWaveFile($outFile)
  $s.Speak([IO.File]::ReadAllText($inFile))
}
$s.Dispose()
";

        public static bool Supported =>
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
            true;
#else
            false;
#endif

        static string ScriptPath()
        {
            string p = Path.Combine(Dir, "speak.ps1");
            if (!File.Exists(p) || File.ReadAllText(p) != Script) File.WriteAllText(p, Script);
            return p;
        }

        static string RunPs(string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass " + args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            using (var p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(timeoutMs);
                return o;
            }
        }

        public static Task<List<Voice>> ListVoices()
        {
            if (!Supported) return Task.FromResult(new List<Voice>());
            string script = ScriptPath();
            return Task.Run(() =>
            {
                var list = new List<Voice>();
                try
                {
                    foreach (var line in RunPs($"-File \"{script}\" -mode list", 15000).Split('\n'))
                    {
                        var parts = line.Trim().Split('|');
                        if (parts.Length < 2 || parts[0].Length == 0) continue;
                        // English voices only
                        if (parts.Length > 2 && !parts[2].StartsWith("en")) continue;
                        list.Add(new Voice { name = parts[0], female = parts[1].Trim() == "Female" });
                    }
                }
                catch (Exception e) { UnityEngine.Debug.LogWarning("[StageReady AI] Could not list voices: " + e.Message); }
                return list;
            });
        }

        /// <summary>Synthesises text to a WAV file; returns its path or null.</summary>
        public static Task<string> Synthesize(string text, string voice, int rate)
        {
            if (!Supported) return Task.FromResult<string>(null);
            string script = ScriptPath();
            string id = Guid.NewGuid().ToString("N");
            string inFile = Path.Combine(Dir, id + ".txt"), outFile = Path.Combine(Dir, id + ".wav");
            return Task.Run(() =>
            {
                try
                {
                    File.WriteAllText(inFile, text);
                    RunPs($"-File \"{script}\" -mode speak -inFile \"{inFile}\" -outFile \"{outFile}\" -voice \"{voice ?? ""}\" -rate {rate}", 30000);
                    File.Delete(inFile);
                    return File.Exists(outFile) ? outFile : null;
                }
                catch (Exception e) { UnityEngine.Debug.LogWarning("[StageReady AI] TTS failed: " + e.Message); return null; }
            });
        }

        /// <summary>Loads a 16-bit PCM WAV file as an AudioClip (and deletes the file).</summary>
        public static AudioClip LoadWav(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            byte[] d = File.ReadAllBytes(path);
            try { File.Delete(path); } catch { }
            if (d.Length < 44) return null;
            int channels = 1, rate = 22050, bits = 16, dataOff = -1, dataLen = 0;
            int p = 12;
            while (p + 8 <= d.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(d, p, 4);
                int len = BitConverter.ToInt32(d, p + 4);
                if (id == "fmt ")
                {
                    channels = BitConverter.ToInt16(d, p + 10);
                    rate = BitConverter.ToInt32(d, p + 12);
                    bits = BitConverter.ToInt16(d, p + 22);
                }
                else if (id == "data") { dataOff = p + 8; dataLen = Math.Min(len, d.Length - dataOff); break; }
                p += 8 + len + (len & 1);
            }
            if (dataOff < 0 || bits != 16) return null;
            int n = dataLen / 2;
            var f = new float[n];
            for (int i = 0; i < n; i++) f[i] = BitConverter.ToInt16(d, dataOff + i * 2) / 32768f;
            var clip = AudioClip.Create("BoardVoice", n / channels, channels, rate, false);
            clip.SetData(f, 0);
            return clip;
        }
    }
}
