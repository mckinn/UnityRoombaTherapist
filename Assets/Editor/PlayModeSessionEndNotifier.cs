#if UNITY_EDITOR
using System;
using System.Net;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Calls /session/end when Play mode is stopped from the Editor's Stop
/// button - the one way a session can end that neither Shift+Escape nor
/// the LLM's "stop" directive covers, since both of those are in-game
/// logic that assumes the game keeps running long enough to finish an
/// async call. Editor-only: none of this exists in a built game, where
/// there is no Stop button and the normal in-game paths are the only way
/// a session ends. Deliberately does NOT reload any scene - unlike
/// SessionManager.EndSession(), there's nothing to reload into once the
/// Editor has returned to Edit mode.
/// </summary>
[InitializeOnLoad]
public static class PlayModeSessionEndNotifier
{
    private const string BaseUrl = "http://localhost:8000";

    static PlayModeSessionEndNotifier()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingPlayMode)
        {
            return;
        }

        if (SessionManager.Instance == null || string.IsNullOrEmpty(SessionManager.Instance.SessionId))
        {
            return;
        }

        string sessionId = SessionManager.Instance.SessionId;

        try
        {
            using (WebClient client = new WebClient())
            {
                client.Headers[HttpRequestHeader.ContentType] = "application/json";
                string json = $"{{\"session_id\":\"{sessionId}\"}}";

                // Deliberately a blocking call, not UnityWebRequest - see
                // class doc comment. A short block of the Editor's main
                // thread here is the trade for actually getting the
                // request out before SessionManager is destroyed.
                string responseText = client.UploadString($"{BaseUrl}/session/end", json);
                Debug.Log($"PlayModeSessionEndNotifier: /session/end succeeded for '{sessionId}' on Editor Stop - {responseText}");
            }
        }
        catch (Exception e)
        {
            // Same philosophy as SessionManager.EndSession() - a dead or
            // unreachable Orchestrator must never block anything, Editor
            // Stop included.
            Debug.LogWarning($"PlayModeSessionEndNotifier: /session/end failed for '{sessionId}' on Editor Stop - {e.Message}");
        }
    }
}
#endif