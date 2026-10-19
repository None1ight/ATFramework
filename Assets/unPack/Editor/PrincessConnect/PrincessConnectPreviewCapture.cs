using System;
using System.IO;
using ATFramework.Presentation;
using UnityEditor;
using UnityEngine;

namespace ATFramework.Editor
{
    /// <summary>显式菜单启动的 Game View 验证；不自动进入或退出 Play。</summary>
    public static class PrincessConnectPreviewCapture
    {
        private static CharacterPreviewSequence s_Preview;
        private static double s_Deadline;
        private static int s_Sample;
        private static bool s_CaptureNext;
        private static bool s_HasError;
        private static readonly CharacterMotion[] Motions =
            (CharacterMotion[])Enum.GetValues(typeof(CharacterMotion));

        [MenuItem("ATFramework/美术/截取公主连结动作验证图")]
        public static void Begin()
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("先打开角色预览场景并进入 Play");
            s_Preview = UnityEngine.Object.FindFirstObjectByType<CharacterPreviewSequence>();
            if (!s_Preview || !s_Preview.IsReady)
                throw new InvalidOperationException("预览场景尚未就绪");
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            Application.logMessageReceived += OnLog;
            Directory.CreateDirectory("work/princess-connect/visual");
            s_Sample = 0;
            s_CaptureNext = false;
            s_HasError = false;
            s_Deadline = 0;
            EditorApplication.update += Tick;
        }

        private static void OnLog(string text, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) s_HasError = true;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying || !s_Preview || s_HasError)
            {
                Finish();
                return;
            }
            if (EditorApplication.timeSinceStartup < s_Deadline) return;
            if (s_Sample >= Motions.Length * 2)
            {
                s_Preview.ShowMotion(CharacterMotion.Idle, false);
                Finish();
                Debug.Log("[ATFramework] Princess Connect visual capture complete: 16 Game View frames.");
                return;
            }
            var motion = Motions[s_Sample / 2];
            var left = s_Sample % 2 == 1;
            if (!s_CaptureNext)
            {
                s_Preview.ShowMotion(motion, left);
                foreach (var view in UnityEngine.Object.FindObjectsByType<SpineCharacterView>(FindObjectsSortMode.None))
                {
                    view.Animation.timeScale = 1;
                    var duration = view.Animation.AnimationState.GetCurrent(0).Animation.Duration;
                    view.Animation.Update(Mathf.Max(view.Profile.MixDuration, duration * 0.5f));
                    view.Animation.LateUpdate();
                    view.Animation.timeScale = 0;
                }
                s_CaptureNext = true;
                s_Deadline = EditorApplication.timeSinceStartup + 0.5;
            }
            else
            {
                ScreenCapture.CaptureScreenshot($"work/princess-connect/visual/{s_Sample:00}-{motion}-{(left ? "left" : "right")}.png");
                s_Sample++;
                s_CaptureNext = false;
                s_Deadline = EditorApplication.timeSinceStartup + 0.25;
            }
        }

        private static void Finish()
        {
            EditorApplication.update -= Tick;
            Application.logMessageReceived -= OnLog;
            if (EditorApplication.isPlaying)
                foreach (var view in UnityEngine.Object.FindObjectsByType<SpineCharacterView>(FindObjectsSortMode.None))
                    view.Animation.timeScale = 1;
        }
    }
}
