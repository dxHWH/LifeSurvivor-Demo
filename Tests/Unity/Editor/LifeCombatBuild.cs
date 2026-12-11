using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;

/// <summary>仅在测试工程内构建已保存的正式入口，检查运行时代码与全部序列化引用能进入 Windows Player。</summary>
public static class LifeCombatBuild
{
    public static void BuildWindows()
    {
        try
        {
            var scenes = EditorBuildSettings.scenes.Where(x => x.enabled).Select(x => x.path).ToArray();
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                target = BuildTarget.StandaloneWindows64,
                locationPathName = "Build/LifeSurvivor.exe",
                options = BuildOptions.Development
            });
            File.WriteAllText("life-build-results.txt", "Result=" + report.summary.result + "\nErrors=" + report.summary.totalErrors + "\nWarnings=" + report.summary.totalWarnings + "\nSize=" + report.summary.totalSize + "\nScenes=" + string.Join(",", scenes));
            EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
        catch (Exception error)
        {
            File.WriteAllText("life-build-results.txt", error.ToString());
            EditorApplication.Exit(1);
        }
    }
}
