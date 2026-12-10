using UnityEngine;

namespace StageReady
{
    /// <summary>
    /// Spoken audience / board questions on the headset with Android's built-in text-to-speech, when the headset
    /// has a speech engine. If it doesn't, Available stays false and the questions are shown as captions only
    /// (with the person's mouth moving). On the PC the Windows voices are used instead (WindowsTTS).
    /// </summary>
    public static class SRSpeech
    {
        public static bool Available { get; private set; }
        public static string Status { get; private set; } = "not started";

#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject s_Tts;
        static bool s_Started;
        static int s_Id;

        class InitListener : AndroidJavaProxy
        {
            public InitListener() : base("android.speech.tts.TextToSpeech$OnInitListener") { }
            void onInit(int status)
            {
                if (status == 0 && s_Tts != null)
                {
                    try
                    {
                        var locale = new AndroidJavaObject("java.util.Locale", "en", "US");
                        int r = s_Tts.Call<int>("setLanguage", locale);
                        Available = r >= 0;
                        Status = Available ? "ready" : "no English voice (" + r + ")";
                    }
                    catch (System.Exception e) { Status = "setLanguage failed: " + e.Message; }
                }
                else Status = "no speech engine (" + status + ")";
                Debug.Log("[StageReady] Headset speech: " + Status);
            }
        }
#endif

        /// <summary>Starts the speech engine (once). Safe to call anywhere.</summary>
        public static void Init()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (s_Started) return;
            s_Started = true;
            Status = "starting";
            try
            {
                var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                {
                    try { s_Tts = new AndroidJavaObject("android.speech.tts.TextToSpeech", activity, new InitListener()); }
                    catch (System.Exception e) { Status = "no speech engine: " + e.Message; Debug.Log("[StageReady] Headset speech: " + Status); }
                }));
            }
            catch (System.Exception e) { Status = "no speech engine: " + e.Message; }
#endif
        }

        /// <summary>Says the text out loud. pitch ~0.8 (deep) .. 1.3 (high).</summary>
        public static bool Speak(string text, float pitch, float rate = 1f)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Available || s_Tts == null || string.IsNullOrEmpty(text)) return false;
            try
            {
                s_Tts.Call<int>("setPitch", pitch);
                s_Tts.Call<int>("setSpeechRate", rate);
                var bundle = new AndroidJavaObject("android.os.Bundle");
                int r = s_Tts.Call<int>("speak", text, 0, bundle, "sr" + (++s_Id));
                return r == 0;
            }
            catch (System.Exception e) { Debug.LogWarning("[StageReady] Headset speech failed: " + e.Message); return false; }
#else
            return false;
#endif
        }

        public static bool IsSpeaking
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                try { return s_Tts != null && s_Tts.Call<bool>("isSpeaking"); } catch { return false; }
#else
                return false;
#endif
            }
        }

        public static void Stop()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try { s_Tts?.Call<int>("stop"); } catch { }
#endif
        }
    }
}
