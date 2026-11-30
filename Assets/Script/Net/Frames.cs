using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>
/// 所有 WebSocket 帧的唯一构造入口。业务代码里不要再手拼 JSON。
/// 帧格式：数据帧以 '{' 开头；命令帧是纯字符串（Start / P / R / End）。
/// </summary>
public static class Frames
{
    // ---------------- Unity → 小车 ----------------

    /// <summary>{"cmd":"map","Width":..,"Height":..,"Cells":[掩码...]}</summary>
    public static string Map(MapFileData map)
    {
        if (map == null) return null;

        int[] mask = TransformMap.EncodeCells(map);
        StringBuilder sb = new StringBuilder(72 + mask.Length * 3);
        sb.Append("{\"cmd\":\"").Append(NetProtocol.CmdMap).Append('"')
          .Append(",\"Width\":").Append(Int(map.Width))
          .Append(",\"Height\":").Append(Int(map.Height))
          .Append(",\"Cells\":[");

        for (int i = 0; i < mask.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(Int(mask[i]));
        }

        sb.Append("]}");
        return sb.ToString();
    }

    /// <summary>{"cmd":"meta","Version":"x.0","Points":[{"X","Y","type"}...]}</summary>
    public static string Meta(MapMetaData meta)
    {
        if (meta == null) return null;

        string version = string.IsNullOrEmpty(meta.Version) ? MapMetaData.DefaultVersion : meta.Version;

        StringBuilder sb = new StringBuilder(128);
        sb.Append("{\"cmd\":\"").Append(NetProtocol.CmdMeta).Append('"')
          .Append(",\"Version\":\"").Append(version).Append('"')
          .Append(",\"Points\":[");

        bool first = true;
        if (meta.Points != null)
        {
            for (int i = 0; i < meta.Points.Length; i++)
            {
                MapPoint p = meta.Points[i];
                if (p == null) continue;

                if (!first) sb.Append(',');
                first = false;

                sb.Append("{\"X\":").Append(Int(p.X))
                  .Append(",\"Y\":").Append(Int(p.Y))
                  .Append(",\"type\":").Append(Int(p.type))
                  .Append('}');
            }
        }

        sb.Append("]}");
        return sb.ToString();
    }

    // ---------------- 版本协商 ----------------

    /// <summary>{"cmd":"ack","x":1,"n":1}</summary>
    public static string Ack(int x, int n)
    {
        return "{\"cmd\":\"ack\",\"x\":" + Int(x) + ",\"n\":" + Int(n) + "}";
    }

    /// <summary>{"cmd":"no","x":1,"n":3}  n = 已被占用的最大号</summary>
    public static string No(int x, int n)
    {
        return "{\"cmd\":\"no\",\"x\":" + Int(x) + ",\"n\":" + Int(n) + "}";
    }

    /// <summary>{"cmd":"req","x":1,"n":1}（车端参考实现）</summary>
    public static string Req(int x, int n)
    {
        return "{\"cmd\":\"req\",\"x\":" + Int(x) + ",\"n\":" + Int(n) + "}";
    }

    /// <summary>{"cmd":"push","Points":[...]}（车端参考实现）</summary>
    public static string Push(IList<MapPoint> points)
    {
        StringBuilder sb = new StringBuilder(64);
        sb.Append("{\"cmd\":\"").Append(NetProtocol.CmdPush).Append("\",\"Points\":[");

        bool first = true;
        if (points != null)
        {
            for (int i = 0; i < points.Count; i++)
            {
                MapPoint p = points[i];
                if (p == null) continue;

                if (!first) sb.Append(',');
                first = false;

                sb.Append("{\"X\":").Append(Int(p.X))
                  .Append(",\"Y\":").Append(Int(p.Y))
                  .Append(",\"type\":").Append(Int(p.type))
                  .Append('}');
            }
        }

        sb.Append("]}");
        return sb.ToString();
    }

    private static string Int(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
