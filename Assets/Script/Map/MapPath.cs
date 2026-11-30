using System;
using System.IO;
using UnityEngine;

/// <summary>
/// 地图文件的根路径。
///
/// - 编辑器里用 `Assets/MAPS`（能在 Project 窗口直接看到、直接改）；
/// - 打包后用 `persistentDataPath/MAPS`（可写），首次运行从 `StreamingAssets/MAPS` 复制初始地图；
/// - 写盘用的临时目录用 `temporaryCachePath`（任何平台都可写）。
///
/// 所有地图/`_M` 的读写都必须经过这里，不要再直接用 Application.dataPath。
/// </summary>
public static class MapPath
{
    private const string FolderName = "MAPS";

    /// <summary>地图本体所在目录。</summary>
    public static string Root
    {
        get
        {
#if UNITY_EDITOR
            return Path.Combine(Application.dataPath, FolderName);
#else
            return Path.Combine(Application.persistentDataPath, FolderName);
#endif
        }
    }

    /// <summary>`_M` 文件所在目录。</summary>
    public static string MetaRoot
    {
        get { return Path.Combine(Root, "META"); }
    }

    /// <summary>写盘用的临时目录。</summary>
    public static string TempDir
    {
        get { return Application.temporaryCachePath; }
    }

    /// <summary>随包发布的只读初始地图目录（打包后才用）。</summary>
    public static string StreamingRoot
    {
        get { return Path.Combine(Application.streamingAssetsPath, FolderName); }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void BootstrapOnLoad()
    {
        Bootstrap();
    }

    /// <summary>
    /// 确保可写目录存在；打包后首次运行时，把 StreamingAssets 里的初始地图补进来。
    /// 只补缺失的文件，不覆盖用户已经改过的。
    /// </summary>
    public static void Bootstrap()
    {
        try
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(MetaRoot);

#if !UNITY_EDITOR
            if (Directory.Exists(StreamingRoot))
            {
                CopyMissingJson(StreamingRoot, Root);

                string streamMeta = Path.Combine(StreamingRoot, "META");
                if (Directory.Exists(streamMeta)) CopyMissingJson(streamMeta, MetaRoot);
            }

            Debug.Log("[MapPath] 地图目录: " + Root);
#endif
        }
        catch (Exception e)
        {
            Debug.LogError("[MapPath] 初始化失败: " + e.Message);
        }
    }

    /// <summary>
    /// 跨卷安全的"移动"：同卷直接 Move；跨卷时退化成复制 + 删除。
    /// 地图文件写盘都走这里，避免临时目录和工程目录不在同一个盘时失败。
    /// </summary>
    public static void MoveReplace(string source, string target)
    {
        if (File.Exists(target)) File.Delete(target);

        try
        {
            File.Move(source, target);
        }
        catch (IOException)
        {
            File.Copy(source, target, true);
            File.Delete(source);
        }
    }

    private static void CopyMissingJson(string from, string to)
    {
        Directory.CreateDirectory(to);

        string[] files = Directory.GetFiles(from, "*.json");
        int copied = 0;

        for (int i = 0; i < files.Length; i++)
        {
            string target = Path.Combine(to, Path.GetFileName(files[i]));
            if (File.Exists(target)) continue;

            File.Copy(files[i], target);
            copied++;
        }

        if (copied > 0) Debug.Log("[MapPath] 从 StreamingAssets 复制了 " + copied + " 个文件到 " + to);
    }
}
