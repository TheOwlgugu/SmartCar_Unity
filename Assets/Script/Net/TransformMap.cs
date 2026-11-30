/// <summary>
/// 地图模型 → 传输用位掩码（纯数据转换，不负责组帧；组帧见 Frames）。
/// 位定义：N=1, E=2, S=4, W=8, R=16。
/// </summary>
public static class TransformMap
{
    public const int BitN = 1;
    public const int BitE = 2;
    public const int BitS = 4;
    public const int BitW = 8;
    public const int BitR = 16;

    public static int EncodeCell(MapCell cell)
    {
        if (cell == null || !cell.R) return 0;

        int value = BitR;
        if (cell.N) value |= BitN;
        if (cell.E) value |= BitE;
        if (cell.S) value |= BitS;
        if (cell.W) value |= BitW;
        return value;
    }

    public static int[] EncodeCells(MapFileData data)
    {
        if (data == null || data.Cells == null) return new int[0];

        int[] mask = new int[data.Cells.Length];
        for (int i = 0; i < data.Cells.Length; i++)
        {
            mask[i] = EncodeCell(data.Cells[i]);
        }
        return mask;
    }
}
