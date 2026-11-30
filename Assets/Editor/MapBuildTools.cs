#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 打包前的辅助工具：把编辑器里编辑好的地图同步到 StreamingAssets，
/// 这样打包后首次运行才有初始地图可复制（见 MapPath.Bootstrap）。
/// </summary>
public static class MapBuildTools
{
    [MenuItem("Tools/地图/同步到 StreamingAssets")]
    public static void SyncToStreamingAssets()
    {
        string from = Path.Combine(Application.dataPath, "MAPS");
        string to = Path.Combine(Application.streamingAssetsPath, "MAPS");

        if (!Directory.Exists(from))
        {
            EditorUtility.DisplayDialog("同步地图", "找不到 " + from, "好");
            return;
        }

        int copied = CopyAll(from, to);

        string metaFrom = Path.Combine(from, "META");
        if (Directory.Exists(metaFrom))
        {
            copied += CopyAll(metaFrom, Path.Combine(to, "META"));
        }

        AssetDatabase.Refresh();
        Debug.Log("[MapBuildTools] 已同步 " + copied + " 个文件到 " + to);
    }

    private static int CopyAll(string from, string to)
    {
        Directory.CreateDirectory(to);

        string[] files = Directory.GetFiles(from, "*.json");
        for (int i = 0; i < files.Length; i++)
        {
            File.Copy(files[i], Path.Combine(to, Path.GetFileName(files[i])), true);
        }
        return files.Length;
    }
}
#endif
