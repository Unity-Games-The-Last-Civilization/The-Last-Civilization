#if UNITY_EDITOR
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using SDGAdventure.SharedPlayer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SDGAdventure.DeveloperDebug
{
    public static class DebugSessionLauncher
    {
        private const string Menu = "SDG Adventure/Developer Debug/建立隔離測試工作階段";

        [MenuItem(Menu, true)]
        private static bool Available() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isCompiling && !MainlineShortcut.IsIsolated();

        [MenuItem(Menu)]
        private static void Launch()
        {
            if (!Available() || EditorSceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("請先儲存場景並結束 Play Mode。");

            var source = Directory.GetParent(Application.dataPath);
            string id = Guid.NewGuid().ToString("N");
            string target = Path.Combine(source.Parent.FullName, "TestProjects", "OnDemand",
                "Shared-Developer-Debug-R1.0", id);
            if (Directory.Exists(target)) throw new IOException(target);
            foreach (string folder in new[] { "Assets", "Packages", "ProjectSettings" })
                CopyDirectory(Path.Combine(source.FullName, folder), Path.Combine(target, folder));

            // Only the new project receives its own persistentDataPath and PlayerPrefs identity.
            string settings = Path.Combine(target, "ProjectSettings", "ProjectSettings.asset");
            string text = File.ReadAllText(settings);
            text = ReplaceSetting(text, "companyName", MainlineShortcut.Company);
            text = ReplaceSetting(text, "productName", id);
            File.WriteAllText(settings, text);
            File.WriteAllText(Path.Combine(target, MainlineShortcut.Marker), id);
            Process.Start(new ProcessStartInfo(EditorApplication.applicationPath,
                $"-projectPath \"{target}\" -executeMethod {typeof(DebugSessionLauncher).FullName}.OpenMenu")
                { UseShellExecute = false });
        }

        private static string ReplaceSetting(string text, string key, string value)
        {
            var line = new Regex("^  " + key + ": [^\\r\\n]*", RegexOptions.Multiline);
            if (line.Matches(text).Count != 1) throw new InvalidDataException(key);
            return line.Replace(text, "  " + key + ": " + value);
        }

        private static void CopyDirectory(string source, string target)
        {
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                throw new IOException(source);
            Directory.CreateDirectory(target);
            foreach (string path in Directory.EnumerateFileSystemEntries(source))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException(path);
                string destination = Path.Combine(target, Path.GetFileName(path));
                if ((attributes & FileAttributes.Directory) != 0) CopyDirectory(path, destination);
                else File.Copy(path, destination);
            }
        }

        public static void OpenMenu()
        {
            if (!MainlineShortcut.IsIsolated()) throw new InvalidOperationException("隔離工作階段驗證失敗。");
            EditorSceneManager.OpenScene(OfficialFrontEndSession.ScenePath);
            UnityEngine.Debug.Log("F10 隔離測試工作階段 " + Application.persistentDataPath);
        }
    }
}
#endif
