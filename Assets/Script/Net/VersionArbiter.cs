using System.Collections.Generic;

/// <summary>
/// 仲裁器对外的动作。由 DataCenter 实现——真正的发消息、落数据都在那边。
/// 仲裁器本身不碰 JSON、不碰 Unity，所以能在 batchmode 里直接跑协议测试。
/// </summary>
public interface IVersionHost
{
    void SendAck(string carId, int x, int n);
    void SendNo(string carId, int x, int n);

    /// <summary>把一批点合并进地图，返回新增数量（由实现方负责只取障碍、去重、判越界）。</summary>
    int ApplyPoints(IList<MapPoint> points);

    /// <summary>一批结束，请用新的大版本广播当前的 M。</summary>
    void BroadcastMeta(int versionX);
}

/// <summary>
/// 版本仲裁：req / ack / no / push 的全部判断逻辑。
///
/// 一批 = 一次申领窗口。同一批里允许多台车同时持有号（1.1 / 1.2 / 1.3…），
/// 每个号独立超时；超时视为"这个包已处理"，不阻塞其他包。
/// 所有申领落地后批次结束：有新增 → 大版本 +1、小版本归 0、广播；无新增 → 版本不动。
/// </summary>
public class VersionArbiter
{
    private class Claim
    {
        public string CarId;
        public int N;
        public float Deadline;
    }

    private readonly IVersionHost host;
    private readonly float claimTimeout;
    private readonly int maxClaimsPerBatch;
    private readonly List<Claim> claims = new List<Claim>();

    private static readonly List<string> NoExpired = new List<string>();

    private int mergedThisBatch;

    public int VersionX { get; private set; }
    public int NextN { get; private set; }
    public bool BatchOpen { get; private set; }
    public int PendingClaims { get { return claims.Count; } }

    public VersionArbiter(int versionX, float claimTimeout, int maxClaimsPerBatch, IVersionHost host)
    {
        VersionX = versionX < 1 ? 1 : versionX;
        this.claimTimeout = claimTimeout > 0f ? claimTimeout : 5f;
        this.maxClaimsPerBatch = maxClaimsPerBatch > 0 ? maxClaimsPerBatch : 8;
        this.host = host;
        NextN = 1;
    }

    // ---------------- 请求 ----------------

    public void OnRequest(string carId, int x, int n, float now)
    {
        if (string.IsNullOrEmpty(carId)) return;

        if (x != VersionX)
        {
            SendNo(carId);
            return;
        }

        if (!BatchOpen)
        {
            BatchOpen = true;
            NextN = 1;
            mergedThisBatch = 0;
        }

        if (n != NextN || claims.Count >= maxClaimsPerBatch || HasClaim(carId))
        {
            SendNo(carId);
            return;
        }

        claims.Add(new Claim
        {
            CarId = carId,
            N = n,
            Deadline = now + claimTimeout
        });

        NextN = n + 1;
        host.SendAck(carId, VersionX, n);
    }

    /// <summary>返回 false 表示这辆车没有有效申领（迟到或重复的 push）。</summary>
    public bool OnPush(string carId, IList<MapPoint> points)
    {
        Claim claim = FindClaim(carId);
        if (claim == null) return false;

        int added = host.ApplyPoints(points);

        claims.Remove(claim);
        mergedThisBatch += added;

        TryCloseBatch();
        return true;
    }

    // ---------------- 超时 / 断线 ----------------

    /// <summary>推进时间，返回这一帧超时的车辆（通常为空）。</summary>
    public IList<string> Tick(float now)
    {
        if (claims.Count == 0) return NoExpired;

        List<string> expired = null;

        for (int i = claims.Count - 1; i >= 0; i--)
        {
            if (now < claims[i].Deadline) continue;

            if (expired == null) expired = new List<string>();
            expired.Add(claims[i].CarId);
            claims.RemoveAt(i);
        }

        if (expired == null) return NoExpired;

        TryCloseBatch();
        return expired;
    }

    public bool OnCarDisconnected(string carId)
    {
        Claim claim = FindClaim(carId);
        if (claim == null) return false;

        claims.Remove(claim);
        TryCloseBatch();
        return true;
    }

    public List<string> ClaimCarIds()
    {
        List<string> ids = new List<string>(claims.Count);
        for (int i = 0; i < claims.Count; i++) ids.Add(claims[i].CarId);
        return ids;
    }

    // ---------------- 内部 ----------------

    private void TryCloseBatch()
    {
        if (!BatchOpen || claims.Count > 0) return;

        BatchOpen = false;

        if (mergedThisBatch <= 0)
        {
            NextN = 1;
            return;
        }

        VersionX++;
        NextN = 1;
        mergedThisBatch = 0;

        host.BroadcastMeta(VersionX);
    }

    private void SendNo(string carId)
    {
        int occupied = NextN - 1;
        if (occupied < 0) occupied = 0;

        host.SendNo(carId, VersionX, occupied);
    }

    private Claim FindClaim(string carId)
    {
        for (int i = 0; i < claims.Count; i++)
        {
            if (claims[i].CarId == carId) return claims[i];
        }
        return null;
    }

    private bool HasClaim(string carId)
    {
        return FindClaim(carId) != null;
    }

    /// <summary>从 "x.n" 里取出大版本；解析失败按 1 处理。</summary>
    public static int ParseMajor(string version)
    {
        if (string.IsNullOrEmpty(version)) return 1;

        int dot = version.IndexOf('.');
        string major = dot >= 0 ? version.Substring(0, dot) : version;

        int value;
        if (int.TryParse(major, out value) && value > 0) return value;
        return 1;
    }
}
