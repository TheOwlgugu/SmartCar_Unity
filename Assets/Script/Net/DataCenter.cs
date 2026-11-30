using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 版本协商的适配器：解析消息 → 交给 VersionArbiter → 执行动作（发帧 / 改数据）。
/// 仲裁规则本身在 VersionArbiter 里；这里只负责收发、日志，以及把点写进 MapSession。
/// 生命周期由 ActiveMode 控制：Start → Begin(session)，End → Shutdown()。
/// </summary>
public class DataCenter : MonoBehaviour, IVersionHost
{
    [Header("版本协议")]
    [Tooltip("一个申领从 ack 到收到 push 的最长等待，超时视为该包已处理")]
    [SerializeField] private float claimTimeout = 5f;

    [Tooltip("一批最多接受多少次更新，防止车群无限追加")]
    [SerializeField] private int maxClaimsPerBatch = 8;

    [SerializeField] private bool verboseLog = true;

    private MapSession session;
    private VersionArbiter arbiter;

    // 已经拿到过完整快照的车；掉线后会被移出，重连时会重新补发
    private readonly HashSet<string> syncedCars = new HashSet<string>();

    public bool Running { get; private set; }
    public int VersionX { get { return arbiter != null ? arbiter.VersionX : 0; } }
    public int PendingClaims { get { return arbiter != null ? arbiter.PendingClaims : 0; } }

    // ---------------- 生命周期 ----------------

    public void Begin(MapSession target)
    {
        if (target == null || !target.IsReady)
        {
            Debug.LogError("[DataCenter] MapSession 未就绪，无法启动");
            return;
        }

        if (Running) Shutdown();

        session = target;
        arbiter = new VersionArbiter(VersionArbiter.ParseMajor(target.Meta.Version), claimTimeout, maxClaimsPerBatch, this);

        NetworkServerManager.MessageReceived += OnMessage;
        NetworkServerManager.CarsChanged += OnCarsChanged;

        Running = true;

        // Start 之后手上必须有完整快照：给当前在线的每台车补一份（幂等，重复发无害）
        syncedCars.Clear();
        SyncAllConnectedCars();

        Debug.Log("[DataCenter] 启动，大版本 " + arbiter.VersionX + "，小版本从 1 开始");
    }

    public void Shutdown()
    {
        if (!Running) return;

        NetworkServerManager.MessageReceived -= OnMessage;
        NetworkServerManager.CarsChanged -= OnCarsChanged;

        // 收尾落盘：批次还没收口就 End 时，已合并的点也不会丢（没有改动就不写）
        if (session != null && session.IsDirty) session.SaveMeta();

        Running = false;
        arbiter = null;
        session = null;
        syncedCars.Clear();

        Debug.Log("[DataCenter] 停止");
    }

    private void OnDestroy()
    {
        Shutdown();
    }

    private void Update()
    {
        if (!Running || arbiter == null) return;

        IList<string> expired = arbiter.Tick(Time.unscaledTime);
        for (int i = 0; i < expired.Count; i++)
        {
            Debug.LogWarning("[DataCenter] " + expired[i] + " 的申领超时，按已处理跳过");
        }
    }

    private void OnCarsChanged()
    {
        if (!Running || arbiter == null) return;

        // 1) 掉线的车：作废它持有的申领
        List<string> claimed = arbiter.ClaimCarIds();
        for (int i = 0; i < claimed.Count; i++)
        {
            if (NetworkServerManager.Find(claimed[i]) != null) continue;

            if (arbiter.OnCarDisconnected(claimed[i]))
            {
                Debug.LogWarning("[DataCenter] " + claimed[i] + " 已断开，作废它的申领");
            }
        }

        // 2) 把已经不在线的车从"已同步"里移除，这样它重连时会重新拿到快照
        List<CarInfo> cars = NetworkServerManager.Snapshot();
        HashSet<string> alive = new HashSet<string>();
        for (int i = 0; i < cars.Count; i++) alive.Add(cars[i].Id);
        syncedCars.RemoveWhere(id => !alive.Contains(id));

        // 3) 新上线的车（含重连）：补发 map + meta
        for (int i = 0; i < cars.Count; i++)
        {
            if (syncedCars.Contains(cars[i].Id)) continue;
            if (SendSnapshot(cars[i].Id)) syncedCars.Add(cars[i].Id);
        }
    }

    private void SyncAllConnectedCars()
    {
        List<CarInfo> cars = NetworkServerManager.Snapshot();
        for (int i = 0; i < cars.Count; i++)
        {
            if (syncedCars.Contains(cars[i].Id)) continue;
            if (SendSnapshot(cars[i].Id)) syncedCars.Add(cars[i].Id);
        }
    }

    /// <summary>给单台车补发完整快照（先图后点，和 Send 按钮的顺序一致）。</summary>
    private bool SendSnapshot(string carId)
    {
        if (session == null || !session.IsReady) return false;

        bool mapOk = NetworkServerManager.SendTo(carId, Frames.Map(session.Map));
        bool metaOk = NetworkServerManager.SendTo(carId, Frames.Meta(session.Meta));

        if (!mapOk || !metaOk)
        {
            Debug.LogWarning("[DataCenter] 补发失败: " + carId + "（map=" + mapOk + ", meta=" + metaOk + "），等它下次上线再试");
            return false;
        }

        if (verboseLog)
        {
            Debug.Log("[DataCenter] 补发 map + meta 给 " + carId + "（版本 " + session.Meta.Version + "）");
        }
        return true;
    }

    // ---------------- 收消息 ----------------

    private void OnMessage(string carId, string frame)
    {
        if (!Running || arbiter == null) return;
        if (string.IsNullOrEmpty(frame) || frame[0] != '{') return;

        IncomingMessage msg;
        try
        {
            msg = JsonUtility.FromJson<IncomingMessage>(frame);
        }
        catch
        {
            return;
        }

        if (msg == null) return;

        if (msg.cmd == NetProtocol.CmdReq)
        {
            if (verboseLog) Debug.Log("[DataCenter] req " + msg.x + "." + msg.n + " <- " + carId);
            arbiter.OnRequest(carId, msg.x, msg.n, Time.unscaledTime);
        }
        else if (msg.cmd == NetProtocol.CmdPush)
        {
            bool accepted = arbiter.OnPush(carId, msg.Points);
            if (!accepted) Debug.LogWarning("[DataCenter] " + carId + " 没有有效申领就 push，忽略");
        }
    }

    // ---------------- IVersionHost ----------------

    public void SendAck(string carId, int x, int n)
    {
        NetworkServerManager.SendTo(carId, Frames.Ack(x, n));
        if (verboseLog) Debug.Log("[DataCenter] ack " + x + "." + n + " -> " + carId);
    }

    public void SendNo(string carId, int x, int n)
    {
        NetworkServerManager.SendTo(carId, Frames.No(x, n));
        if (verboseLog) Debug.Log("[DataCenter] no " + x + "." + n + " -> " + carId);
    }

    public int ApplyPoints(IList<MapPoint> points)
    {
        if (session == null || points == null) return 0;

        int added = 0;
        for (int i = 0; i < points.Count; i++)
        {
            MapPoint p = points[i];
            if (p == null) continue;
            if (p.type != (int)MapPointType.Obstacle) continue;   // 起点/终点不接受车端修改

            if (session.AddObstacle(p.X, p.Y)) added++;
        }
        return added;
    }

    public void BroadcastMeta(int versionX)
    {
        if (session == null) return;

        session.Meta.Version = versionX + ".0";

        // 先落盘、再广播：磁盘上的版本永远不低于已经发出去的版本
        if (!session.SaveMeta())
        {
            Debug.LogWarning("[DataCenter] 新版本落盘失败，仍继续广播（本轮数据可能丢）");
        }

        string frame = Frames.Meta(session.Meta);
        int sent = NetworkServerManager.SendToAll(frame);

        Debug.Log("[DataCenter] 本批结束，广播新版本 " + versionX + ".0 给 " + sent
                  + " 台车（障碍共 " + session.Meta.ObstacleCount() + " 个）");
    }
}
