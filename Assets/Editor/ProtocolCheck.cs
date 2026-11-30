#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/// <summary>
/// 版本协商的协议自检（纯逻辑，不碰场景、不碰网络）。
/// 用法：Unity.exe -batchmode -quit -projectPath ... -executeMethod AllChecks.Run
/// 结果写到工程根目录 ProtocolCheck.result.txt。
/// </summary>
public static class ProtocolCheck
{
    private class FakeHost : IVersionHost
    {
        public readonly List<string> Events = new List<string>();
        public int Applied;

        public void SendAck(string carId, int x, int n) { Events.Add("ack " + carId + " " + x + "." + n); }
        public void SendNo(string carId, int x, int n) { Events.Add("no " + carId + " " + x + "." + n); }
        public void BroadcastMeta(int versionX) { Events.Add("broadcast " + versionX + ".0"); }

        public int ApplyPoints(IList<MapPoint> points)
        {
            int added = 0;
            if (points != null)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    if (points[i] != null && points[i].type == (int)MapPointType.Obstacle) added++;
                }
            }
            Applied += added;
            return added;
        }

        public string Last() { return Events.Count > 0 ? Events[Events.Count - 1] : ""; }
    }

    private static StringBuilder report;
    private static int failures;

    public static void Run()
    {
        report = new StringBuilder();
        failures = 0;
        report.AppendLine("=== ProtocolCheck ===");

        try
        {
            CheckParseMajor();
            CheckBatchFlow();
        }
        catch (Exception e)
        {
            failures++;
            report.AppendLine("[EXCEPTION] " + e);
        }

        report.AppendLine(failures == 0 ? "RESULT: ALL PASS" : "RESULT: " + failures + " FAILURE(S)");

        string path = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "ProtocolCheck.result.txt"));
        File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));

        Debug.Log(report.ToString());
        if (failures > 0) Debug.LogError("[ProtocolCheck] " + failures + " failure(s)");
    }

    private static void Check(string name, bool ok, string detail)
    {
        if (ok) report.AppendLine("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")"));
        else { failures++; report.AppendLine("[FAIL] " + name + "  " + detail); }
    }

    private static void CheckParseMajor()
    {
        Check("ParseMajor(\"3.7\") = 3", VersionArbiter.ParseMajor("3.7") == 3, VersionArbiter.ParseMajor("3.7").ToString());
        Check("ParseMajor(\"\") = 1", VersionArbiter.ParseMajor("") == 1, VersionArbiter.ParseMajor("").ToString());
        Check("ParseMajor(\"12\") = 12", VersionArbiter.ParseMajor("12") == 12, VersionArbiter.ParseMajor("12").ToString());
    }

    private static void CheckBatchFlow()
    {
        FakeHost host = new FakeHost();
        VersionArbiter arb = new VersionArbiter(1, 5f, 8, host);

        Check("初始大版本 1", arb.VersionX == 1, arb.VersionX.ToString());

        // 三台车申领 1.1 / 1.2 / 1.3。故意让 car3 晚 2 秒申领，
        // 这样后面的超时检查只会命中 car2（car2 的 deadline=5，car3 的 deadline=7）。
        arb.OnRequest("car1", 1, 1, 0f);
        arb.OnRequest("car2", 1, 2, 0f);
        arb.OnRequest("car3", 1, 3, 2f);

        Check("三台车都拿到 ack", host.Events.Count == 3
              && host.Events[0] == "ack car1 1.1"
              && host.Events[1] == "ack car2 1.2"
              && host.Events[2] == "ack car3 1.3",
              string.Join(" | ", host.Events.ToArray()));
        Check("待办申领 = 3", arb.PendingClaims == 3, arb.PendingClaims.ToString());

        // 第四台车抢 1.1 → 应被拒，并被告知已占用到 1.3
        arb.OnRequest("car4", 1, 1, 2f);
        Check("第四台车被拒，提示 1.3", host.Last() == "no car4 1.3", host.Last());

        // car1 推送
        bool ok1 = arb.OnPush("car1", Points(1));
        Check("car1 push 被接受", ok1, ok1.ToString());
        Check("合并后待办 = 2", arb.PendingClaims == 2, arb.PendingClaims.ToString());

        // 没有申领的车推送 → 忽略
        bool ok4 = arb.OnPush("car4", Points(1));
        Check("无申领的 push 被忽略", !ok4, ok4.ToString());

        // car2 超时（deadline = 5，car3 的 deadline = 7，所以只命中 car2）
        IList<string> expired = arb.Tick(6f);
        Check("car2 超时被移除", expired.Count == 1 && expired[0] == "car2",
              string.Join(",", new List<string>(expired).ToArray()));
        Check("超时后待办 = 1", arb.PendingClaims == 1, arb.PendingClaims.ToString());

        // car3 推送 → 批次收口
        int before = host.Events.Count;
        bool ok3 = arb.OnPush("car3", Points(1));
        Check("car3 push 被接受", ok3, ok3.ToString());
        Check("批次收口 → 广播 2.0", host.Last() == "broadcast 2.0", host.Last());
        Check("收口后大版本 = 2", arb.VersionX == 2, arb.VersionX.ToString());
        Check("收口后待办 = 0", arb.PendingClaims == 0, arb.PendingClaims.ToString());

        // 迟到的 car2 推送 → 忽略
        bool late = arb.OnPush("car2", Points(1));
        Check("超时后的迟到 push 被忽略", !late, late.ToString());

        // 旧大版本的申领 → no 2.0
        arb.OnRequest("car1", 1, 1, 7f);
        Check("旧大版本申领被拒 → no 2.0", host.Last() == "no car1 2.0", host.Last());

        // 新大版本申领
        arb.OnRequest("car1", 2, 1, 7f);
        Check("新大版本申领被接受 → ack 2.1", host.Last() == "ack car1 2.1", host.Last());

        // 车辆断开 → 申领作废，批次结束但没有新增，不应广播
        int eventsBeforeDrop = host.Events.Count;
        bool dropped = arb.OnCarDisconnected("car1");
        Check("断线后申领被作废", dropped && arb.PendingClaims == 0, arb.PendingClaims.ToString());
        Check("无新增时收口不广播", host.Events.Count == eventsBeforeDrop,
              "events " + eventsBeforeDrop + " -> " + host.Events.Count);
        Check("无新增时大版本不变", arb.VersionX == 2, arb.VersionX.ToString());

        // car1 重新申领 2.1 应该还能用（批次已重新打开）
        arb.OnRequest("car1", 2, 1, 8f);
        Check("收口后可重新申领 2.1", host.Last() == "ack car1 2.1", host.Last());

        // 重复申领：同一辆车不能同时占两个号
        arb.OnRequest("car1", 2, 2, 8f);
        Check("同一辆车重复申领被拒", host.Last().StartsWith("no car1 2."), host.Last());
    }

    private static List<MapPoint> Points(int count)
    {
        List<MapPoint> list = new List<MapPoint>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(new MapPoint { X = i, Y = i, type = (int)MapPointType.Obstacle });
        }
        return list;
    }
}
#endif
