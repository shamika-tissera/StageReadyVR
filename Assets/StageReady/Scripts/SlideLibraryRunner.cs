using System.Collections;
using UnityEngine;

namespace StageReady
{
    /// <summary>Hidden helper that runs SlideLibrary's loading coroutine and survives scene changes.</summary>
    public class SlideLibraryRunner : MonoBehaviour
    {
        static SlideLibraryRunner s_Instance;

        public static void Run(IEnumerator routine)
        {
            if (!s_Instance)
            {
                var go = new GameObject("SlideLibrary") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                s_Instance = go.AddComponent<SlideLibraryRunner>();
            }
            s_Instance.StartCoroutine(routine);
        }
    }
}
