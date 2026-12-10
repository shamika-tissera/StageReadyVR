using UnityEngine;

namespace StageReady.AI
{
    /// <summary>
    /// The Ollama server the app starts with (built into the app). Set it in Unity with Stage Ready > AI Server (Ollama);
    /// on the headset you can change it in the main menu (AI SERVER), which is then saved on the headset.
    /// Lives at Assets/StageReady/Resources/StageReadyAIServer.asset.
    /// </summary>
    public class OllamaServerDefaults : ScriptableObject
    {
        public const string ResourceName = "StageReadyAIServer";

        [Tooltip("Address of the Ollama server, e.g. http://192.168.1.50:11434 (the port defaults to 11434).")]
        public string serverUrl = OllamaSettings.DefaultUrl;
        [Tooltip("Model name exactly as in 'ollama list', e.g. qwen2.5:3b or llama3.2.")]
        public string model = OllamaSettings.DefaultModel;
        [Tooltip("Only if the server sits behind a proxy that needs one (sent as 'Authorization: Bearer <key>'). Leave empty for a plain Ollama server.")]
        public string apiKey = "";
        [Tooltip("Off: the audience and board use the built-in question bank only.")]
        public bool enabled = true;

        [Header("Speech recognition (Whisper on the server)")]
        [Tooltip("On: what you say is sent, one sentence at a time, to a Whisper server, so the audience and the board " +
                 "react to your words on the headset too (on the PC the local Whisper is used when this is off).")]
        public bool speechOnServer = false;
        [Tooltip("OpenAI-style transcription endpoint. Empty: the server address above + /v1/audio/transcriptions.")]
        public string speechUrl = "";
        [Tooltip("Whisper model name the server expects, e.g. Systran/faster-whisper-small.en or whisper-1.")]
        public string speechModel = OllamaSettings.DefaultSpeechModel;
        [Tooltip("Only if the speech server needs a different key. Empty: the API key above is used.")]
        public string speechApiKey = "";
    }
}
