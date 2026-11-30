/// <summary>
/// 两端的协议常量。改任何一个都要同步改 docs/protocol-v1.md 和 Nano 端。
/// 帧格式规则：以 '{' 开头的按 JSON 解析，其余按命令字符串处理（大小写不敏感）。
/// </summary>
public static class NetProtocol
{
    // ---- 小车 → Unity（JSON）----
    public const string CmdHello = "hello";        // {"cmd":"hello","carId":"car01"}

    // ---- Unity → 小车（JSON）----
    public const string CmdMap = "map";            // {"cmd":"map","Width":..,"Height":..,"Cells":[..]}
    public const string CmdMeta = "meta";          // {"cmd":"meta","Version":"1.0","Points":[..]}

    // ---- Unity → 小车（纯字符串命令）----
    public const string CmdStart = "Start";        // 开始这一轮
    public const string CmdPause = "P";            // 暂停（幂等）
    public const string CmdResume = "R";           // 继续（幂等）
    public const string CmdEnd = "End";            // 结束这一轮，权限最高

    // ---- 版本协商（DataCenter）----
    public const string CmdReq = "req";            // 车 → 服 {"cmd":"req","x":1,"n":1}
    public const string CmdAck = "ack";            // 服 → 车 {"cmd":"ack","x":1,"n":1}
    public const string CmdNo = "no";              // 服 → 车 {"cmd":"no","x":1,"n":2}  n = 已占用的最大号
    public const string CmdPush = "push";          // 车 → 服 {"cmd":"push","Points":[...]}

    /// <summary>单字符命令表，方便 Nano 端用最短路径匹配。</summary>
    public static bool IsSingleCharCommand(string frame)
    {
        return !string.IsNullOrEmpty(frame) && frame.Length == 1;
    }
}
