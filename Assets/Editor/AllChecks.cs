#if UNITY_EDITOR
/// <summary>
/// 跑全部自检：地图数据链 + 协议仲裁。
/// 用法：Unity.exe -batchmode -quit -projectPath ... -executeMethod AllChecks.Run
/// </summary>
public static class AllChecks
{
    public static void Run()
    {
        MapSchemaCheck.Run();
        ProtocolCheck.Run();
    }
}
#endif
