using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// ACTIVE 里的连接列表：把当前在线车辆渲染成一个可滚动列表。
/// 数据来自 NetworkServerManager.Snapshot()，本组件只负责开关与显示。
/// 单独拆出来之后，ActiveMode 只管状态机，不再管列表渲染。
/// </summary>
public class CarListView : MonoBehaviour
{
    [Header("面板")]
    [Tooltip("整个连接窗口的根节点（默认关闭）")]
    [SerializeField] private GameObject panel;

    [Tooltip("列表内容父节点（ScrollView 的 Content）")]
    [SerializeField] private Transform content;

    [Tooltip("每一行的预制体，里面要有一个 TMP_Text")]
    [SerializeField] private GameObject itemPrefab;

    [Tooltip("没有车时显示的提示（可选）")]
    [SerializeField] private GameObject emptyHint;

    [Tooltip("没绑行预制体时的兜底文本（可选）")]
    [SerializeField] private TMP_Text fallbackText;

    [Header("显示")]
    [Tooltip("是否在每行里显示地址/在线时长")]
    [SerializeField] private bool showDetails = true;

    [SerializeField] private float refreshInterval = 0.3f;

    // id -> 行对象 / 行文本（文本没变就不改，避免每 0.3 秒重建 TMP）
    private readonly Dictionary<string, GameObject> items = new Dictionary<string, GameObject>();
    private readonly Dictionary<string, string> itemText = new Dictionary<string, string>();

    private float nextRefresh;

    public bool IsOpen { get { return panel != null && panel.activeSelf; } }

    private void Awake()
    {
        if (panel != null) panel.SetActive(false);
    }

    // ---------------- 开关 ----------------

    public void Toggle()
    {
        SetOpen(!IsOpen);
    }

    public void SetOpen(bool open)
    {
        if (panel == null)
        {
            Debug.LogWarning("[CarListView] 没有绑定 Panel，无法显示连接列表");
            return;
        }

        panel.SetActive(open);
        nextRefresh = 0f;

        if (open) RefreshNow();
    }

    private void Update()
    {
        if (!IsOpen) return;
        if (Time.unscaledTime < nextRefresh) return;

        nextRefresh = Time.unscaledTime + Mathf.Max(0.1f, refreshInterval);
        RefreshNow();
    }

    // ---------------- 刷新 ----------------

    public void RefreshNow()
    {
        List<CarInfo> cars = NetworkServerManager.Snapshot();

        if (emptyHint != null) emptyHint.SetActive(cars.Count == 0);

        if (itemPrefab != null && content != null)
        {
            SyncItems(cars);
        }
        else if (fallbackText != null)
        {
            fallbackText.text = BuildTextBlob(cars);
        }
    }

    /// <summary>按 id 增删行，只更新变化过的文本。</summary>
    private void SyncItems(List<CarInfo> cars)
    {
        HashSet<string> alive = new HashSet<string>();

        for (int i = 0; i < cars.Count; i++)
        {
            CarInfo car = cars[i];
            alive.Add(car.Id);

            GameObject item;
            if (!items.TryGetValue(car.Id, out item) || item == null)
            {
                item = Instantiate(itemPrefab, content);
                item.name = "Car_" + car.Id;
                items[car.Id] = item;
                itemText[car.Id] = null;
            }

            string line = FormatCar(car);
            string previous;
            if (itemText.TryGetValue(car.Id, out previous) && previous == line) continue;

            TMP_Text text = item.GetComponentInChildren<TMP_Text>();
            if (text != null) text.text = line;
            itemText[car.Id] = line;
        }

        // 清理已经下线的行
        List<string> stale = null;
        foreach (KeyValuePair<string, GameObject> pair in items)
        {
            if (alive.Contains(pair.Key)) continue;
            if (stale == null) stale = new List<string>();
            stale.Add(pair.Key);
        }

        if (stale == null) return;

        for (int i = 0; i < stale.Count; i++)
        {
            GameObject item = items[stale[i]];
            if (item != null)
            {
                item.SetActive(false);
                Destroy(item);
            }
            items.Remove(stale[i]);
            itemText.Remove(stale[i]);
        }
    }

    private string FormatCar(CarInfo car)
    {
        if (!showDetails) return car.Id;

        StringBuilder sb = new StringBuilder();
        sb.Append(car.Id).Append("   ").Append(car.Address)
          .Append(" OnLine ").Append(Mathf.FloorToInt(car.ConnectedSeconds)).Append("s")
          .Append("   Idle ").Append(Mathf.FloorToInt(car.IdleSeconds)).Append("s");
        if (car.ObstacleReports > 0) sb.Append("   OB ").Append(car.ObstacleReports);
        return sb.ToString();
    }

    private static string BuildTextBlob(List<CarInfo> cars)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("已连接 ").Append(cars.Count).Append(" 台\n");

        for (int i = 0; i < cars.Count; i++)
        {
            CarInfo car = cars[i];
            sb.Append(car.Online ? "● " : "○ ").Append(car.Id)
              .Append("   ").Append(car.Address)
              .Append("   在线 ").Append(Mathf.FloorToInt(car.ConnectedSeconds)).Append("s")
              .Append('\n');
        }
        return sb.ToString();
    }
}
