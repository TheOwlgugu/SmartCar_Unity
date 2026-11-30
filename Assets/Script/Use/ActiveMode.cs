using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum ActiveState
{
    Idle = 0,
    Sending = 1,
    SendOk = 2,
    SendErr = 3,
    Running = 4,
    Paused = 5
}

/// <summary>
/// ACTIVE 子模式：把地图发给小车、开始/暂停/结束这一轮，并显示连接状况。
/// 状态分两层：连接层（有没有车）只影响显示，会话层（Idle/Running/Paused…）才决定按钮。
/// </summary>
public class ActiveMode : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private UseMap useMap;
    [SerializeField] private DataCenter dataCenter;
    [SerializeField] private GameObject activeRoot;
    [SerializeField] private TMP_Text stateText;

    [Header("按钮")]
    [SerializeField] private Button sendButton;
    [SerializeField] private Button startButton;
    [SerializeField] private Button stopButton;
    [SerializeField] private Button endButton;
    [SerializeField] private Button connectButton;

    [Header("连接窗口")]
    [SerializeField] private CarListView connectList;

    [Header("状态文字颜色")]
    [SerializeField] private Color noConColor = new Color(1f, 0.25f, 0.25f);
    [SerializeField] private Color readyColor = Color.white;
    [SerializeField] private Color sendingColor = new Color(1f, 0.85f, 0.2f);
    [SerializeField] private Color okColor = new Color(0.3f, 1f, 0.4f);
    [SerializeField] private Color errColor = new Color(1f, 0.25f, 0.25f);
    [SerializeField] private Color runningColor = new Color(0.3f, 1f, 0.6f);
    [SerializeField] private Color pausedColor = new Color(1f, 0.6f, 0.1f);

    [Header("时序")]
    [Tooltip("OK / ERR 显示多久后回到 Ready")]
    [SerializeField] private float transientSeconds = 0.5f;

    private ActiveState state = ActiveState.Idle;
    private bool isActive;
    private bool mapSent;
    private float transientUntil;

    private string lastText;
    private Color lastColor;
    private int lastButtonMask = -1;

    public bool IsActive { get { return isActive; } }
    public ActiveState State { get { return state; } }

    private void Awake()
    {
        if (useMap == null) useMap = FindObjectOfType<UseMap>();
        if (dataCenter == null) dataCenter = FindObjectOfType<DataCenter>();

        if (sendButton != null) sendButton.onClick.AddListener(SendMap);
        if (startButton != null) startButton.onClick.AddListener(StartRun);
        if (stopButton != null) stopButton.onClick.AddListener(TogglePause);
        if (endButton != null) endButton.onClick.AddListener(EndRound);
        if (connectButton != null) connectButton.onClick.AddListener(ToggleConnectList);

        if (activeRoot != null) activeRoot.SetActive(false);
    }

    private void OnEnable()
    {
        NetworkServerManager.CarsChanged += Refresh;
    }

    private void OnDisable()
    {
        NetworkServerManager.CarsChanged -= Refresh;
    }

    // ---------------- 进出 ----------------

    public void Enter()
    {
        isActive = true;
        state = ActiveState.Idle;
        mapSent = false;
        lastButtonMask = -1;

        if (activeRoot != null) activeRoot.SetActive(true);
        if (connectList != null) connectList.SetOpen(false);

        Debug.Log("[Active] 进入 ACTIVE 模式");
        Refresh();
    }

    public void Exit()
    {
        if (state == ActiveState.Running || state == ActiveState.Paused)
        {
            NetworkServerManager.SendToAll(NetProtocol.CmdEnd);
            Debug.Log("[Active] 退出前已发送 End");
        }

        if (dataCenter != null) dataCenter.Shutdown();

        isActive = false;
        state = ActiveState.Idle;
        lastButtonMask = -1;

        if (connectList != null) connectList.SetOpen(false);
        if (activeRoot != null) activeRoot.SetActive(false);
    }

    // ---------------- 操作 ----------------

    public void SendMap()
    {
        if (state != ActiveState.Idle) return;

        int carCount = NetworkServerManager.OnlineCarCount;
        if (carCount == 0) { Fail("没有在线的小车"); return; }

        if (useMap == null || useMap.Map == null || useMap.Meta == null)
        {
            Fail("地图或节点信息还没加载");
            return;
        }

        bool hasStart = useMap.Meta.IsSet(MapPointType.Start, useMap.Width, useMap.Height);
        bool hasGoal = useMap.Meta.IsSet(MapPointType.Goal, useMap.Width, useMap.Height);
        if (!hasStart || !hasGoal)
        {
            Fail("起点或终点还没设置");
            return;
        }

        state = ActiveState.Sending;
        Refresh();

        string mapFrame = Frames.Map(useMap.Map);
        string metaFrame = Frames.Meta(useMap.Meta);

        int sent = NetworkServerManager.SendToAll(mapFrame);
        sent += NetworkServerManager.SendToAll(metaFrame);
        int expected = carCount * 2;

        if (sent >= expected)
        {
            mapSent = true;
            state = ActiveState.SendOk;
            transientUntil = Time.unscaledTime + transientSeconds;
            Debug.Log("[Active] 地图 + 节点已发送给 " + carCount + " 台车");
        }
        else
        {
            state = ActiveState.SendErr;
            transientUntil = Time.unscaledTime + transientSeconds;
            Debug.LogWarning("[Active] 发送不完整: 期望 " + expected + " 帧，实际成功 " + sent);
        }

        Refresh();
    }

    public void StartRun()
    {
        if (state != ActiveState.Idle) return;

        if (!mapSent) { Debug.LogWarning("[Active] 还没成功发送地图，不能开始"); return; }
        if (NetworkServerManager.OnlineCarCount == 0) return;

        int sent = NetworkServerManager.SendToAll(NetProtocol.CmdStart);
        if (sent == 0) { Debug.LogWarning("[Active] Start 没有送达任何小车"); return; }

        state = ActiveState.Running;
        Debug.Log("[Active] 开始，已通知 " + sent + " 台车");

        // 版本协商的仲裁者跟着这一轮生命周期走
        if (dataCenter != null) dataCenter.Begin(useMap != null ? useMap.Session : null);

        Refresh();
    }

    /// <summary>同一个按钮：Running → 暂停，Paused → 继续。命令是幂等的，重复发不会翻转。</summary>
    public void TogglePause()
    {
        if (state == ActiveState.Running)
        {
            NetworkServerManager.SendToAll(NetProtocol.CmdPause);
            state = ActiveState.Paused;
            Debug.Log("[Active] 已发送 P（暂停）");
        }
        else if (state == ActiveState.Paused)
        {
            NetworkServerManager.SendToAll(NetProtocol.CmdResume);
            state = ActiveState.Running;
            Debug.Log("[Active] 已发送 R（继续）");
        }
        else
        {
            return;
        }

        Refresh();
    }

    public void EndRound()
    {
        if (state != ActiveState.Running && state != ActiveState.Paused) return;

        NetworkServerManager.SendToAll(NetProtocol.CmdEnd);
        state = ActiveState.Idle;

        if (dataCenter != null) dataCenter.Shutdown();

        Debug.Log("[Active] 本轮结束（End）");
        Refresh();
    }

    private void Fail(string reason)
    {
        state = ActiveState.SendErr;
        transientUntil = Time.unscaledTime + transientSeconds;
        Debug.LogWarning("[Active] " + reason);
        Refresh();
    }

    // ---------------- 每帧刷新 ----------------

    private void Update()
    {
        if (!isActive) return;

        if ((state == ActiveState.SendOk || state == ActiveState.SendErr) && Time.unscaledTime >= transientUntil)
        {
            state = ActiveState.Idle;
        }

        Refresh();
    }

    private void Refresh()
    {
        if (stateText != null)
        {
            string text;
            Color color;
            BuildDisplay(out text, out color);

            if (text != lastText || color != lastColor)
            {
                stateText.text = text;
                stateText.color = color;
                lastText = text;
                lastColor = color;
            }
        }

        int mask = BuildButtonMask();
        if (mask != lastButtonMask)
        {
            ApplyButtonMask(mask);
            lastButtonMask = mask;
        }
    }

    private void BuildDisplay(out string text, out Color color)
    {
        if (NetworkServerManager.OnlineCarCount == 0)
        {
            text = "NO CON";
            color = noConColor;
            return;
        }

        switch (state)
        {
            case ActiveState.Sending: text = "Sending"; color = sendingColor; break;
            case ActiveState.SendOk: text = "OK"; color = okColor; break;
            case ActiveState.SendErr: text = "ERR"; color = errColor; break;
            case ActiveState.Running: text = "Running"; color = runningColor; break;
            case ActiveState.Paused: text = "Paused"; color = pausedColor; break;
            default: text = "Ready"; color = readyColor; break;
        }
    }

    private int BuildButtonMask()
    {
        int mask = 0;

        if (NetworkServerManager.OnlineCarCount > 0)
        {
            if (state == ActiveState.Idle) mask |= 1;                    // Send
            if (state == ActiveState.Idle && mapSent) mask |= 2;         // Start
        }

        if (state == ActiveState.Running || state == ActiveState.Paused)
        {
            mask |= 4;                                                   // Stop / 继续
            mask |= 8;                                                   // End
        }

        return mask;
    }

    private void ApplyButtonMask(int mask)
    {
        if (sendButton != null) sendButton.interactable = (mask & 1) != 0;
        if (startButton != null) startButton.interactable = (mask & 2) != 0;
        if (stopButton != null) stopButton.interactable = (mask & 4) != 0;
        if (endButton != null) endButton.interactable = (mask & 8) != 0;
    }

    // ---------------- 连接窗口 ----------------

    public void ToggleConnectList()
    {
        if (connectList != null) connectList.Toggle();
    }
}
