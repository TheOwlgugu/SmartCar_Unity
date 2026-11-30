using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using Fleck;

/// <summary>服务端记录的一台小车。</summary>
public class CarConnection
{
    public string Id;
    public string Address;
    public IWebSocketConnection Socket;
    public float ConnectedAt;
    public float LastSeen;
    public int ObstacleReports;

    public bool Online { get { return Socket != null && Socket.IsAvailable; } }
}

/// <summary>给 UI 用的只读快照。</summary>
public struct CarInfo
{
    public string Id;
    public string Address;
    public float ConnectedSeconds;
    public float IdleSeconds;
    public int ObstacleReports;
    public bool Online;
}

/// <summary>
/// WebSocket 服务器（Fleck，端口 8082）。
/// Fleck 的回调跑在后台线程，所以一律先塞进队列，统一在 Update 里处理——
/// 这样车辆登记表只在主线程被读写，不用加锁，UI 也能安全访问。
/// </summary>
public class NetworkServerManager : MonoBehaviour
{
    [Header("服务器端口")]
    [SerializeField] private int port = 8082;

    private WebSocketServer server;
    private readonly List<CarConnection> cars = new List<CarConnection>();
    private readonly ConcurrentQueue<ServerEvent> events = new ConcurrentQueue<ServerEvent>();

    private enum EventKind { Open, Close, Message }

    private struct ServerEvent
    {
        public EventKind Kind;
        public IWebSocketConnection Socket;
        public string Text;
    }

    private static NetworkServerManager instance;

    public static NetworkServerManager Instance { get { return instance; } }
    public static int CarCount { get { return instance != null ? instance.cars.Count : 0; } }

    /// <summary>只统计 socket 仍然可用的车。离线僵尸连接不算，用它来判断"能不能发"。</summary>
    public static int OnlineCarCount
    {
        get
        {
            if (instance == null) return 0;

            int online = 0;
            for (int i = 0; i < instance.cars.Count; i++)
            {
                if (instance.cars[i].Online) online++;
            }
            return online;
        }
    }

    /// <summary>车辆上下线时触发（主线程）。</summary>
    public static event Action CarsChanged;

    /// <summary>收到任意一帧原始消息（主线程）：carId, 原始文本。DataCenter 用这个。</summary>
    public static event Action<string, string> MessageReceived;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoCreate()
    {
        var go = new GameObject("[NetworkServerManager]");
        go.AddComponent<NetworkServerManager>();
        DontDestroyOnLoad(go);
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
    }

    private void Start()
    {
        server = new WebSocketServer("ws://0.0.0.0:" + port);
        server.RestartAfterListenError = true;

        server.Start(socket =>
        {
            socket.OnOpen = () => events.Enqueue(new ServerEvent { Kind = EventKind.Open, Socket = socket });
            socket.OnClose = () => events.Enqueue(new ServerEvent { Kind = EventKind.Close, Socket = socket });
            socket.OnMessage = message => events.Enqueue(new ServerEvent { Kind = EventKind.Message, Socket = socket, Text = message });
            socket.OnError = error => Debug.LogWarning("[网络服务器] 连接异常: " + error.Message);
        });

        Debug.Log("[网络服务器] 监听 ws://0.0.0.0:" + port);
    }

    private void Update()
    {
        ServerEvent evt;
        while (events.TryDequeue(out evt))
        {
            switch (evt.Kind)
            {
                case EventKind.Open: HandleOpen(evt.Socket); break;
                case EventKind.Close: HandleClose(evt.Socket); break;
                case EventKind.Message: HandleMessage(evt.Socket, evt.Text); break;
            }
        }
    }

    // ---------------- 连接维护 ----------------

    private void HandleOpen(IWebSocketConnection socket)
    {
        string ip = socket.ConnectionInfo.ClientIpAddress;
        string address = ip + ":" + socket.ConnectionInfo.ClientPort;

        CarConnection car = new CarConnection
        {
            Id = MakeUniqueId("car-" + ip),
            Address = address,
            Socket = socket,
            ConnectedAt = Time.unscaledTime,
            LastSeen = Time.unscaledTime
        };

        cars.Add(car);
        Debug.Log("[网络服务器] 小车已连接: " + car.Id + " (" + address + ")");
        NotifyCarsChanged();
    }

    private void HandleClose(IWebSocketConnection socket)
    {
        CarConnection car = FindBySocket(socket);
        if (car == null) return;

        cars.Remove(car);
        Debug.Log("[网络服务器] 小车已断开: " + car.Id + " (" + car.Address + ")");
        NotifyCarsChanged();
    }

    private void HandleMessage(IWebSocketConnection socket, string text)
    {
        CarConnection car = FindBySocket(socket);
        if (car == null) return;

        car.LastSeen = Time.unscaledTime;

        // 转发原始消息（DataCenter 用它处理 req / push 这类版本协商）
        if (MessageReceived != null) MessageReceived(car.Id, text);

        if (string.IsNullOrEmpty(text) || text[0] != '{')
        {
            Debug.Log("[网络服务器] " + car.Id + " 发来非 JSON 帧: " + text);
            return;
        }

        IncomingMessage message;
        try
        {
            message = JsonUtility.FromJson<IncomingMessage>(text);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[网络服务器] 解析失败: " + e.Message + " | " + text);
            return;
        }

        if (message == null || string.IsNullOrEmpty(message.cmd)) return;

        switch (message.cmd)
        {
            case NetProtocol.CmdHello:
                Rename(car, message.carId);
                break;

            // req / push 由 DataCenter 通过 MessageReceived 事件处理，这里不重复路由，也不打日志
            case NetProtocol.CmdReq:
            case NetProtocol.CmdPush:
                break;

            default:
                Debug.Log("[网络服务器] " + car.Id + " 未知 cmd: " + message.cmd);
                break;
        }
    }

    private void Rename(CarConnection car, string requested)
    {
        if (string.IsNullOrEmpty(requested)) return;
        if (car.Id == requested) return;

        string unique = MakeUniqueId(requested, car);
        if (unique == car.Id) return;

        Debug.Log("[网络服务器] 车辆改名: " + car.Id + " -> " + unique);
        car.Id = unique;
        NotifyCarsChanged();
    }

    private string MakeUniqueId(string wanted, CarConnection self = null)
    {
        string candidate = wanted;
        int suffix = 2;

        while (true)
        {
            bool taken = false;
            for (int i = 0; i < cars.Count; i++)
            {
                CarConnection other = cars[i];
                if (other == self) continue;
                if (other.Id == candidate) { taken = true; break; }
            }

            if (!taken) return candidate;
            candidate = wanted + "-" + suffix;
            suffix++;
        }
    }

    private CarConnection FindBySocket(IWebSocketConnection socket)
    {
        for (int i = 0; i < cars.Count; i++)
        {
            if (cars[i].Socket == socket) return cars[i];
        }
        return null;
    }

    public static CarConnection Find(string carId)
    {
        if (instance == null || string.IsNullOrEmpty(carId)) return null;
        for (int i = 0; i < instance.cars.Count; i++)
        {
            if (instance.cars[i].Id == carId) return instance.cars[i];
        }
        return null;
    }

    private void NotifyCarsChanged()
    {
        if (CarsChanged != null) CarsChanged();
    }

    // ---------------- 发送 ----------------

    /// <summary>广播一帧，返回成功发出去的车辆数。</summary>
    public static int SendToAll(string frame)
    {
        return SendToAll(frame, null);
    }

    public static int SendToAll(string frame, string excludeCarId)
    {
        if (instance == null || string.IsNullOrEmpty(frame)) return 0;

        int sent = 0;
        for (int i = instance.cars.Count - 1; i >= 0; i--)
        {
            CarConnection car = instance.cars[i];
            if (excludeCarId != null && car.Id == excludeCarId) continue;
            if (!car.Online) continue;

            try
            {
                car.Socket.Send(frame);
                sent++;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[网络服务器] 发送给 " + car.Id + " 失败: " + e.Message);
            }
        }
        return sent;
    }

    public static bool SendTo(string carId, string frame)
    {
        CarConnection car = Find(carId);
        if (car == null || !car.Online || string.IsNullOrEmpty(frame)) return false;

        try
        {
            car.Socket.Send(frame);
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[网络服务器] 发送给 " + carId + " 失败: " + e.Message);
            return false;
        }
    }

    /// <summary>给 UI 用的快照（主线程调用）。</summary>
    public static List<CarInfo> Snapshot()
    {
        List<CarInfo> result = new List<CarInfo>();
        if (instance == null) return result;

        float now = Time.unscaledTime;
        for (int i = 0; i < instance.cars.Count; i++)
        {
            CarConnection car = instance.cars[i];
            result.Add(new CarInfo
            {
                Id = car.Id,
                Address = car.Address,
                ConnectedSeconds = now - car.ConnectedAt,
                IdleSeconds = now - car.LastSeen,
                ObstacleReports = car.ObstacleReports,
                Online = car.Online
            });
        }
        return result;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
        if (server != null)
        {
            server.Dispose();
            server = null;
        }
        Debug.Log("[网络服务器] 已关闭");
    }
}

/// <summary>服务端收到的小车消息（JsonUtility 会忽略多余字段）。</summary>
[Serializable]
public class IncomingMessage
{
    public string cmd;
    public string carId;
    public int x;
    public int y;
    public int n;
    public MapPoint[] Points;
}
