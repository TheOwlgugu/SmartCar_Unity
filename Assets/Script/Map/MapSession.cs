using System;

/// <summary>
/// 一张地图的运行时数据：地图本体 + 节点信息（_M）。
/// 它不碰场景对象——谁渲染谁自己订阅，这样协议层可以脱离 USE 场景工作。
/// </summary>
public class MapSession
{
    public string MapName { get; private set; }
    public MapFileData Map { get; private set; }
    public MapMetaData Meta { get; private set; }

    /// <summary>新增障碍时触发（视图层用它生成标记物）。</summary>
    public event Action<MapPoint> ObstacleAdded;

    /// <summary>起点/终点/障碍发生任何变化时触发。</summary>
    public event Action Changed;

    public bool IsReady { get { return Map != null && Meta != null; } }

    /// <summary>自上次落盘以来是否有改动。由 Session 自己维护，避免多个调用方各自记账。</summary>
    public bool IsDirty { get; private set; }
    public int Width { get { return Map != null ? Map.Width : 0; } }
    public int Height { get { return Map != null ? Map.Height : 0; } }

    public void Load(string mapName, MapFileData map, MapMetaData meta)
    {
        MapName = mapName;
        Map = map;
        Meta = meta;

        if (IsReady) Meta.Normalize(Map.Width, Map.Height);
    }

    public bool AddObstacle(int x, int y)
    {
        if (!IsReady) return false;
        if (!Meta.AddObstacle(x, y, Map.Width, Map.Height)) return false;

        MapPoint point = new MapPoint { X = x, Y = y, type = (int)MapPointType.Obstacle };

        IsDirty = true;
        if (ObstacleAdded != null) ObstacleAdded(point);
        if (Changed != null) Changed();
        return true;
    }

    public bool SetPoint(MapPointType type, int x, int y)
    {
        if (!IsReady) return false;

        Meta.SetPoint(type, x, y, Map.Width, Map.Height);

        IsDirty = true;
        if (Changed != null) Changed();
        return true;
    }

    /// <summary>把当前 _M 写到磁盘。这是"保存"这个动作本身，和任何按钮无关。</summary>
    public bool SaveMeta()
    {
        if (!IsReady || string.IsNullOrEmpty(MapName)) return false;
        if (!MapMetaJson.Save(MapName, Meta, Map.Width, Map.Height)) return false;

        IsDirty = false;
        return true;
    }
}
