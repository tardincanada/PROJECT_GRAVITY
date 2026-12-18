using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Gravity
{
    /// <summary>
    /// Gera o jogo para Windows sem abrir o Unity na tela.
    /// Uso: Unity.exe -batchmode -quit -projectPath ... -executeMethod Gravity.BuildGame.Run -logFile build_log.txt
    /// Saída: variável GRAVITY_BUILD_DIR (padrão: Builds/ProjectGravity dentro do projeto), executável ProjectGravity.exe.
    /// O jogo monta a cena sozinho (GravityApp.Boot), então basta uma cena vazia com câmera.
    /// </summary>
    public static class BuildGame
    {
        const string ScenePath = "Assets/Gravity/Build/Gravity.unity";

        [MenuItem("Gravity/Gerar executável (Windows)")]
        public static void Run()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            if (!File.Exists(ScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var cam = new GameObject("Main Camera") { tag = "MainCamera" };
                cam.AddComponent<Camera>();
                cam.AddComponent<AudioListener>();
                EditorSceneManager.SaveScene(scene, ScenePath);
            }

            var vr = Type.GetType("Gravity.VrSetup, Gravity.VrSetup");
            if (vr != null) vr.GetMethod("Ensure")?.Invoke(null, null);
            else Debug.LogWarning("[BuildGame] pacote OpenXR ausente: executável sem VR");

            PlayerSettings.productName = "Project Gravity";
            PlayerSettings.companyName = "Gravity";
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;

            string dir = Environment.GetEnvironmentVariable("GRAVITY_BUILD_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Directory.GetCurrentDirectory(), "Builds", "ProjectGravity");
            // gera numa pasta nova e só depois troca: escrever por cima de um jogo aberto corrompe os dados
            string final = dir.TrimEnd('\\', '/');
            string tmp = final + ".novo";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = Path.Combine(tmp, "ProjectGravity.exe"),
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(opts);
            var s = report.summary;
            if (s.result == BuildResult.Succeeded)
            {
                try
                {
                    if (Directory.Exists(final)) Directory.Delete(final, true);
                    Directory.Move(tmp, final);
                    opts.locationPathName = Path.Combine(final, "ProjectGravity.exe");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[BuildGame] não deu para trocar a pasta {final} (o jogo está aberto?). O jogo novo ficou em {tmp}. {e.Message}");
                    if (Application.isBatchMode) EditorApplication.Exit(2);
                    return;
                }
            }
            Debug.Log($"[BuildGame] {s.result}: {opts.locationPathName} ({s.totalSize / (1024 * 1024)} MB, {s.totalTime.TotalSeconds:0} s, {s.totalErrors} erros)");
            if (Application.isBatchMode) EditorApplication.Exit(s.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
