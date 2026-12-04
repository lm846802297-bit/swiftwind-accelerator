using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Huayi.Core
{
    public sealed class AppController
    {
        private readonly object _gate = new object();
        private readonly Timer _timer;
        private int _tick;
        private int _busy;
        private int _heartbeatBusy;
        private int _probeCancel;
        private DateTime _lastHeartbeat = DateTime.MinValue;
        private int _heartbeatFailures;
        private string _directIp;

        public List<Node> Nodes = new List<Node>();
        public string SelectedId;
        public bool SmartMode = true;
        public bool AutoSwitch = true;

        public TunnelPhase Phase = TunnelPhase.Down;
        public string Headline = "未连接";
        public string Subline = "点击上方按钮，开启安全加速";
        public string BusyText;
        public DateTime ConnectedAt = DateTime.MinValue;
        public long Rx;
        public long Tx;
        public long _rxBase;
        public long _txBase;
        public Node ActiveNode;
        public string LastError;
        public string ProbeText;
        public bool Probing;
        public int ProbeDone;
        public int ProbeTotal;
        public string KernelStatus;

        public event Action Changed;

        /// <summary>视图请求切页，由 MainForm 订阅。</summary>
        public event Action<string> NavigateRequested;

        public void RequestNavigate(string page)
        {
            var handler = NavigateRequested;
            if (handler != null) handler(page);
        }

        public void SetSmartMode(bool smart)
        {
            if (SmartMode == smart) return;
            SmartMode = smart;
            Save();
            Notify();
            // 智能/全局只体现在内核配置的规则里，必须重写配置并重启内核，不能再热切 mode。
            if (Phase == TunnelPhase.Up || Phase == TunnelPhase.Starting || Engine.Running)
            {
                Subline = "连接方式已切换，正在按新规则重连…";
                Notify();
                Reconnect();
            }
        }

        public void Reconnect()
        {
            Task.Run(() =>
            {
                try { Engine.Stop(); } catch { }
                Phase = TunnelPhase.Down;
                ConnectAsync();
            });
        }

        public AppController()
        {
            _timer = new Timer(OnTick, null, 1000, 1000);
            Engine.LoadMeta();
            Engine.KillOrphans();
            SystemProxy.RestoreLeftover();
            KernelStatus = Engine.Installed ? "已安装" : "未安装";
        }

        /// <summary>
        /// 免费线路只开系统代理：不建 TUN、不改路由，最坏情况是没加速，不会把整台机器网络掐掉。
        /// 订阅节点才需要 TUN 全量接管。
        /// </summary>
        public static bool ProxyMode
        {
            get { return Engine.CurrentBackend == Engine.Backend.Warp; }
        }

        public bool Busy { get { return Volatile.Read(ref _busy) != 0; } }

        public Node Selected
        {
            get
            {
                lock (_gate)
                {
                    if (SelectedId != null)
                    {
                        var found = Nodes.FirstOrDefault(n => n.Id == SelectedId);
                        if (found != null) return found;
                    }
                    return Nodes.FirstOrDefault();
                }
            }
        }

        public void Notify()
        {
            var handler = Changed;
            if (handler != null) handler();
        }

        public void SetStatus(string headline, string subline)
        {
            Headline = headline;
            Subline = subline;
            Notify();
        }

        // ---------------- 节点 ----------------

        public void Load()
        {
            try
            {
                var state = Store.Load();
                if (state != null)
                {
                    Nodes = state.Nodes ?? new List<Node>();
                    SelectedId = state.SelectedId;
                    SmartMode = state.SmartMode;
                    AutoSwitch = state.AutoSwitch;
                    Log.Info("载入 " + Nodes.Count + " 个节点");
                }
            }
            catch (Exception ex)
            {
                Log.Error("载入状态失败", ex);
            }
            Notify();
        }

        public void Save()
        {
            try
            {
                Store.Save(this);
            }
            catch (Exception ex)
            {
                Log.Error("保存状态失败", ex);
            }
        }

        public void EnsureNodesAsync()
        {
            if (!Engine.Installed) return;
            if (!Engine.HasSource)
            {
                if (Nodes.Count == 0)
                    SetStatus("未连接", Engine.CurrentBackend == Engine.Backend.Warp
                        ? "请先到设置页点「安装内核」获取免费线路"
                        : "请先到设置页填入订阅链接");
                return;
            }

            Task.Run(() =>
            {
                try
                {
                    BusyText = "正在读取订阅节点…";
                    Notify();
                    LoadNodesFromEngine(false);
                    BusyText = null;
                    Notify();
                }
                catch (Exception ex)
                {
                    BusyText = null;
                    Log.Error("读取节点失败", ex);
                    ProbeText = "读取节点失败：" + Short(ex.Message);
                    Notify();
                }
            });
        }

        /// <summary>从内核读出订阅节点；内核没跑就先以「不带 TUN」的方式拉起来做节点探测。</summary>
        private void LoadNodesFromEngine(bool forceRestart)
        {
            if (!Engine.Running || forceRestart) Engine.Start(false, !SmartMode, null);

            var list = Engine.ListProxies();
            if (list.Count == 0) throw new InvalidOperationException("订阅里没有可用节点");

            lock (_gate)
            {
                Nodes = list;
                if (string.IsNullOrEmpty(SelectedId) || Nodes.All(n => n.Id != SelectedId))
                    SelectedId = Nodes[0].Id;
            }
            Save();
        }

        public void RefreshSubscriptionAsync()
        {
            Task.Run(() =>
            {
                try
                {
                    BusyText = "正在更新线路…";
                    Notify();
                    if (Engine.CurrentBackend == Engine.Backend.Warp)
                    {
                        LoadNodesFromEngine(true);
                        BusyText = null;
                        ProbeText = "免费线路已就绪";
                        Notify();
                        return;
                    }
                    if (string.IsNullOrEmpty(Engine.SubscriptionUrl))
                        throw new InvalidOperationException("还没有填写订阅链接");

                    int count = Engine.ImportSubscription(Engine.SubscriptionUrl);
                    LoadNodesFromEngine(true);
                    BusyText = null;
                    ProbeText = "订阅已更新 · " + count + " 个节点";
                    Notify();
                }
                catch (Exception ex)
                {
                    BusyText = null;
                    ProbeText = "更新失败：" + Short(ex.Message);
                    Notify();
                    Log.Error("更新订阅失败", ex);
                }
            });
        }

        public void SelectNode(string id)
        {
            lock (_gate)
            {
                if (Nodes.All(n => n.Id != id)) return;
                SelectedId = id;
            }
            Save();
            Notify();
        }

        public void DeleteNode(string id)
        {
            // 订阅节点由服务商下发，删除只会让它下次又出现，这里直接忽略。
            lock (_gate)
            {
                var node = Nodes.FirstOrDefault(n => n.Id == id);
                if (node == null || node.Source != NodeSource.Import) return;
                Nodes.Remove(node);
                if (SelectedId == id) SelectedId = Nodes.FirstOrDefault() == null ? null : Nodes[0].Id;
            }
            Save();
            Notify();
        }

        public string ImportSubscription(string textOrUrl)
        {
            try
            {
                int count = Engine.ImportSubscription(textOrUrl);
                LoadNodesFromEngine(true);
                Notify();
                return count + " 个节点已导入";
            }
            catch (Exception ex)
            {
                Log.Error("导入订阅失败", ex);
                return "导入失败：" + ex.Message;
            }
        }

        // ---------------- 体检 ----------------

        public void ProbeAllAsync()
        {
            if (Interlocked.Exchange(ref _probeCancel, 1) == 1)
            {
                // 再次点击 = 取消
                Interlocked.Exchange(ref _probeCancel, 0);
                Probing = false;
                ProbeText = "已取消体检";
                Notify();
                return;
            }

            List<Node> snapshot;
            lock (_gate) snapshot = Nodes.ToList();
            if (snapshot.Count == 0) return;

            Probing = true;
            ProbeDone = 0;
            ProbeTotal = snapshot.Count;
            ProbeText = "正在体检 0/" + ProbeTotal;

            Task.Run(() =>
            {
                try
                {
                    if (!Engine.Running) Engine.Start(false, !SmartMode, null);

                    foreach (var node in snapshot)
                    {
                        if (Volatile.Read(ref _probeCancel) != 1) break;
                        ProbeText = "正在体检 " + (ProbeDone + 1) + "/" + ProbeTotal + " · " + node.Name;
                        Notify();

                        // 免费线路要现场建 MASQUE 隧道，第一次握手慢，多给点时间。
                        int timeout = Engine.CurrentBackend == Engine.Backend.Warp ? 15000 : 4000;
                        int delay = Engine.Delay(node.Id, timeout);
                        node.ProbedAt = DateTime.Now;
                        node.LatencyMs = delay;
                        node.Reachable = delay > 0;
                        node.JitterMs = 0;
                        node.Score = delay > 0 ? Math.Max(1, 100 - Math.Min(99, delay / 20)) : 0;
                        ProbeDone++;
                        Notify();
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("体检失败", ex);
                    ProbeText = "体检失败：" + Short(ex.Message);
                }
                finally
                {
                    Probing = false;
                    ProspectFinish(snapshot);
                }
            });
        }

        private void ProspectFinish(List<Node> probed)
        {
            var reachable = probed.Where(n => n.Reachable).OrderByDescending(n => n.Score).ToList();
            if (reachable.Count > 0)
            {
                ProbeText = "体检完成 · " + reachable.Count + "/" + probed.Count + " 条可达 · 最佳 " +
                            reachable[0].Name + " " + reachable[0].LatencyMs + "ms";
                if (AutoPickOnProbe && !Probing)
                {
                    var current = Selected;
                    bool currentWeak = current == null || !current.Reachable ||
                                       (current.Score >= 0 && current.Score < reachable[0].Score - 8);
                    if (currentWeak)
                    {
                        SelectedId = reachable[0].Id;
                    }
                }
            }
            else
            {
                ProbeText = "体检完成 · 没有线路响应探测（可尝试直接连接）";
            }
            Save();
            Notify();
        }

        public bool AutoPickOnProbe = true;

        // ---------------- 连接 ----------------

        public void Toggle()
        {
            if (Phase == TunnelPhase.Up || Phase == TunnelPhase.Starting) DisconnectAsync();
            else ConnectAsync();
        }

        public void ConnectAsync()
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            if (!Engine.Installed)
            {
                Volatile.Write(ref _busy, 0);
                SetStatus("缺少内核", "请到设置页安装 mihomo 内核后再连接");
                return;
            }
            if (!ProxyMode && !Engine.IsElevated)
            {
                Volatile.Write(ref _busy, 0);
                SetStatus("需要管理员权限", "全局接管（TUN）需要管理员：点击此处以管理员身份重启");
                return;
            }
            if (!Engine.HasSource)
            {
                Volatile.Write(ref _busy, 0);
                SetStatus(Engine.CurrentBackend == Engine.Backend.Warp ? "缺少免费线路" : "还没有订阅",
                    Engine.CurrentBackend == Engine.Backend.Warp
                        ? "请到设置页点「安装内核」获取免费线路"
                        : "请到设置页填入订阅链接");
                return;
            }

            Phase = TunnelPhase.Starting;
            Headline = "正在连接";
            Subline = "正在启动内核并选择节点…";
            Notify();

            Task.Run(() =>
            {
                try
                {
                    // 先记下直连出口 IP，用来判断后面的 trace 是不是真的走了隧道。
                    try
                    {
                        var direct = Trace.Fetch(2500);
                        if (direct != null && !string.IsNullOrEmpty(direct.Ip)) _directIp = direct.Ip;
                    }
                    catch { }

                    var chain = BuildAttemptChain();
                    Exception last = null;
                    int index = 0;
                    foreach (var node in chain)
                    {
                        index++;
                        if (index > 1)
                        {
                            Subline = "线路不可用，自动切换 " + node.Name;
                            Notify();
                        }
                        try
                        {
                            var trace = Attempt(node);
                            if (trace != null)
                            {
                                lock (_gate) { SelectedId = node.Id; }
                                ActiveNode = node;
                                Phase = TunnelPhase.Up;
                                ConnectedAt = DateTime.Now;
                                var totals = Engine.Traffic();
                                _rxBase = totals == null ? 0 : -totals[0];
                                _txBase = totals == null ? 0 : -totals[1];
                                Rx = 0;
                                Tx = 0;
                                _heartbeatFailures = 0;
                                _lastHeartbeat = DateTime.Now;
                                Trace.Apply(node, trace);
                                Log.Info("连接成功 " + node.Name + " :: ip=" + trace.Ip +
                                         " colo=" + trace.Colo + " loc=" + trace.Loc);
                                Headline = "已连接";
                                Subline = BuildConnectedSubline(node, trace);
                                LastError = null;
                                Save();
                                Notify();
                                return;
                            }
                            last = new InvalidOperationException("数据面校验失败");
                        }
                        catch (Exception ex)
                        {
                            last = ex;
                            Log.Warn("连接失败 " + node.Name + " :: " + ex.Message);
                        }
                        try { SystemProxy.Disable(); } catch { }
                        try { Engine.Stop(); } catch { }
                    }

                    // 全部线路都失败：确保系统回到直连，别把用户网卡死。
                    try { SystemProxy.Disable(); } catch { }
                    Phase = TunnelPhase.Down;
                    Headline = "连接失败";
                    Subline = ExplainFailure(last);
                    LastError = last == null ? null : last.Message;
                    Notify();
                }
                finally
                {
                    Volatile.Write(ref _busy, 0);
                }
            });
        }

        private List<Node> BuildAttemptChain()
        {
            var list = new List<Node>();
            var selected = Selected;
            if (selected != null) list.Add(selected);

            var ordered = Nodes
                .Where(n => selected == null || n.Id != selected.Id)
                .OrderByDescending(n => n.Reachable)
                .ThenByDescending(n => n.Score)
                .ThenBy(n => n.LatencyMs < 0 ? int.MaxValue : n.LatencyMs)
                .ToList();

            foreach (var node in ordered)
            {
                if (list.Count >= 3) break;
                list.Add(node);
            }
            return list;
        }

        private TraceInfo Attempt(Node node)
        {
            // 关键安全顺序：校验通过之前绝不开系统代理。把死代理留给系统 = 用户整台上不了网。
            if (ProxyMode) { try { SystemProxy.Disable(); } catch { } }
            Engine.Start(!ProxyMode, !SmartMode, node.Id);

            // 真实数据面校验：统一走内核混合端口（和系统代理开没开无关），
            // 出口 IP 变了才认为连通。免费线路（MASQUE）冷启动要 5–10 秒。
            DateTime deadline = DateTime.Now.AddSeconds(45);
            Exception last = null;
            while (DateTime.Now < deadline)
            {
                if (!Engine.Running)
                {
                    Thread.Sleep(300);
                    continue;
                }
                try
                {
                    var trace = Trace.FetchVia(Engine.MixPort, 12000);
                    if (trace != null && !string.IsNullOrEmpty(trace.Ip) && DataPlaneOk(node, trace))
                    {
                        if (ProxyMode) SystemProxy.Enable(Engine.MixPort);
                        return trace;
                    }
                    last = new InvalidOperationException("出口未切换到隧道（warp=" +
                        (trace == null ? "?" : trace.Warp) + " ip=" + (trace == null ? "?" : trace.Ip) + "）");
                }
                catch (Exception ex)
                {
                    last = ex;
                }
                Thread.Sleep(500);
            }

            // 没验通就收摊：撤掉代理、停掉内核，绝不留半连接状态。
            Log.Warn("数据面校验超时 " + node.Name + " :: " + (last == null ? "" : last.Message));
            try { SystemProxy.Disable(); } catch { }
            try { Engine.Stop(); } catch { }
            return null;
        }

        /// <summary>代理模式走 7890 查出口；TUN 模式直连查（已被接管）。</summary>
        private static TraceInfo FetchTrace()
        {
            return ProxyMode ? Trace.FetchVia(Engine.MixPort, 6000) : Trace.Fetch(2500);
        }

        /// <summary>
        /// 真实连通判定：出口 IP 必须和直连时不同，才说明流量真的走了节点。
        /// 只拿到一个 IP 不算连通——没走隧道的请求同样能拿到 IP。
        /// </summary>
        private bool DataPlaneOk(Node node, TraceInfo trace)
        {
            if (string.IsNullOrEmpty(_directIp)) return true; // 拿不到直连基准时只能放行
            return !string.Equals(trace.Ip, _directIp, StringComparison.Ordinal);
        }

        private static string ExplainFailure(Exception last)
        {
            string message = last == null ? "" : last.Message;
            if (message.IndexOf("出口未切换", StringComparison.Ordinal) >= 0)
                return Engine.CurrentBackend == Engine.Backend.Warp
                    ? "免费线路没有生效：稍等几秒再试一次，或在设置页换用订阅"
                    : "节点没有生效：请检查订阅是否过期，或换一个节点再试";
            if (message.IndexOf("内核启动失败", StringComparison.Ordinal) >= 0)
                return Short(message);
            if (message.IndexOf("TUN", StringComparison.Ordinal) >= 0)
                return "创建 TUN 需要管理员权限：请点右上角以管理员身份重启";
            return Short(message);
        }

        private static string BuildConnectedSubline(Node node, TraceInfo trace)
        {
            string region = RegionMap.Describe(node.RegionCode, node.RegionDetail);
            string place = string.IsNullOrEmpty(region) ? "出口地区未知" : region;
            if (!string.IsNullOrEmpty(trace.Ip)) return place + " · " + trace.Ip;
            return place;
        }

        private static string Short(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length > 46 ? text.Substring(0, 46) + "…" : text;
        }

        public void DisconnectAsync()
        {
            Phase = TunnelPhase.Stopping;
            Headline = "正在断开";
            Subline = "正在停止隧道…";
            Notify();

            Task.Run(() =>
            {
                try { SystemProxy.Disable(); } catch { }
                try { Engine.Stop(); }
                catch (Exception ex) { Log.Warn("断开失败 :: " + ex.Message); }

                Phase = TunnelPhase.Down;
                ActiveNode = null;
                ConnectedAt = DateTime.MinValue;
                Rx = 0;
                Tx = 0;
                Headline = "未连接";
                Subline = "点击上方按钮，开启安全加速";
                Notify();
            });
        }

        public void SyncWithSystem()
        {
            if (!Engine.Running && Phase == TunnelPhase.Up)
            {
                Phase = TunnelPhase.Down;
                ActiveNode = null;
                Headline = "未连接";
                Subline = "内核已退出，连接中断";
                Notify();
            }
        }

        // ---------------- 心跳 ----------------

        private void OnTick(object state)
        {
            try
            {
                Interlocked.Increment(ref _tick);

                if (Phase == TunnelPhase.Up)
                {
                    var totals = Engine.Traffic();
                    if (totals != null)
                    {
                        Rx = _rxBase + totals[0];
                        Tx = _txBase + totals[1];
                    }
                }

                if (Phase == TunnelPhase.Up && (DateTime.Now - _lastHeartbeat).TotalSeconds >= 20)
                {
                    QueueHeartbeat();
                }

                Notify();
            }
            catch (Exception ex)
            {
                Log.Error("心跳异常", ex);
            }
        }

        private void QueueHeartbeat()
        {
            if (Interlocked.CompareExchange(ref _heartbeatBusy, 1, 0) != 0) return;
            _lastHeartbeat = DateTime.Now;

            Task.Run(() =>
            {
                try
                {
                    if (Phase != TunnelPhase.Up) return;
                    if (!Engine.Running)
                    {
                        OnHeartbeatFailed("内核已退出");
                        return;
                    }
                    try
                    {
                        var trace = FetchTrace();
                        if (trace == null || string.IsNullOrEmpty(trace.Ip)) throw new InvalidOperationException("空响应");
                        _heartbeatFailures = 0;
                        if (ActiveNode != null)
                        {
                            Trace.Apply(ActiveNode, trace);
                            Subline = BuildConnectedSubline(ActiveNode, trace);
                            Notify();
                        }
                    }
                    catch (Exception ex)
                    {
                        OnHeartbeatFailed(ex.Message);
                    }
                }
                finally
                {
                    Volatile.Write(ref _heartbeatBusy, 0);
                }
            });
        }

        private void OnHeartbeatFailed(string reason)
        {
            _heartbeatFailures++;
            Log.Warn("心跳失败 " + _heartbeatFailures + " :: " + reason);
            if (_heartbeatFailures < 2) return;

            _heartbeatFailures = 0;
            string failedId = ActiveNode == null ? null : ActiveNode.Id;
            string nextId = null;
            lock (_gate)
            {
                var next = Nodes
                    .Where(n => n.Id != failedId)
                    .OrderByDescending(n => n.Reachable)
                    .ThenByDescending(n => n.Score)
                    .FirstOrDefault();
                if (next != null) nextId = next.Id;
            }

            Log.Warn("触发自动换线 -> " + (nextId ?? "none"));
            // 换线前先把系统代理撤掉：否则换线窗口里所有联网应用都指向一个没人听的端口。
            try { SystemProxy.Disable(); } catch { }
            try { Engine.Stop(); } catch { }
            Phase = TunnelPhase.Down;

            if (nextId != null && AutoSwitch)
            {
                SelectedId = nextId;
                ConnectAsync();
            }
            else
            {
                Headline = "连接中断";
                Subline = "心跳失败：" + Short(reason);
                Notify();
            }
        }

        public void OnNetworkChanged()
        {
            if (Phase != TunnelPhase.Up) return;
            Log.Info("检测到网络变化，2 秒后复检");
            Task.Run(() =>
            {
                Thread.Sleep(2000);
                try
                {
                    var trace = FetchTrace();
                    if (trace != null && !string.IsNullOrEmpty(trace.Ip))
                    {
                        if (ActiveNode != null)
                        {
                            Trace.Apply(ActiveNode, trace);
                            Subline = BuildConnectedSubline(ActiveNode, trace);
                        }
                        _heartbeatFailures = 0;
                        Notify();
                    }
                }
                catch (Exception ex)
                {
                    OnHeartbeatFailed("网络切换后无响应：" + ex.Message);
                }
            });
        }

        public string Uptime
        {
            get
            {
                if (Phase != TunnelPhase.Up || ConnectedAt == DateTime.MinValue) return "00:00";
                var span = DateTime.Now - ConnectedAt;
                if (span.TotalHours >= 1) return ((int)span.TotalHours) + ":" + span.Minutes.ToString("00");
                return span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00");
            }
        }

        public void Shutdown()
        {
            try { _timer.Dispose(); } catch { }
            try { SystemProxy.Disable(); } catch { }
            try { Engine.Stop(); } catch { }
            try { Tunnel.UninstallSilently(); } catch { }
        }
    }

    public static class ConfigImporter
    {
        public static string EndpointOf(string config)
        {
            if (string.IsNullOrEmpty(config)) return null;
            foreach (var raw in config.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (!line.StartsWith("Endpoint", StringComparison.OrdinalIgnoreCase)) continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                var value = line.Substring(eq + 1).Trim();
                if (value.Length > 0) return value;
            }
            return null;
        }
    }

    public class PersistedState
    {
        public List<Node> Nodes;
        public string SelectedId;
        public bool SmartMode;
        public bool AutoSwitch;
    }

    public static class Store
    {
        public static void Save(AppController controller)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"selectedId\": ").Append(Json.Escape(controller.SelectedId)).Append(",\n");
            sb.Append("  \"smartMode\": ").Append(controller.SmartMode ? "true" : "false").Append(",\n");
            sb.Append("  \"autoSwitch\": ").Append(controller.AutoSwitch ? "true" : "false").Append(",\n");
            sb.Append("  \"nodes\": [\n");

            List<Node> snapshot;
            lock (controller)
            {
                snapshot = controller.Nodes.ToList();
            }

            for (int i = 0; i < snapshot.Count; i++)
            {
                var n = snapshot[i];
                sb.Append("    {");
                sb.Append("\"id\":").Append(Json.Escape(n.Id)).Append(',');
                sb.Append("\"name\":").Append(Json.Escape(n.Name)).Append(',');
                sb.Append("\"endpoint\":").Append(Json.Escape(n.Endpoint)).Append(',');
                sb.Append("\"source\":").Append(
                    n.Source == NodeSource.Warp ? "\"warp\"" :
                    (n.Source == NodeSource.Subscription ? "\"sub\"" : "\"import\"")).Append(',');
                sb.Append("\"config\":").Append(Json.Escape(n.Config)).Append(',');
                sb.Append("\"preserve\":").Append(n.PreserveAllowedIps ? "true" : "false").Append(',');
                sb.Append("\"regionCode\":").Append(Json.Escape(n.RegionCode)).Append(',');
                sb.Append("\"regionDetail\":").Append(Json.Escape(n.RegionDetail)).Append(',');
                sb.Append("\"regionAt\":").Append(n.RegionCheckedAt == DateTime.MinValue ? "0" : n.RegionCheckedAt.Ticks.ToString()).Append(',');
                sb.Append("\"probeAt\":").Append(n.ProbedAt == DateTime.MinValue ? "0" : n.ProbedAt.Ticks.ToString()).Append(',');
                sb.Append("\"latency\":").Append(n.LatencyMs).Append(',');
                sb.Append("\"jitter\":").Append(n.JitterMs).Append(',');
                sb.Append("\"score\":").Append(n.Score).Append(',');
                sb.Append("\"reachable\":").Append(n.Reachable ? "true" : "false");
                sb.Append("}");
                if (i < snapshot.Count - 1) sb.Append(',');
                sb.Append('\n');
            }

            sb.Append("  ]\n}\n");
            File.WriteAllText(Paths.StatePath, sb.ToString(), new UTF8Encoding(false));
        }

        public static PersistedState Load()
        {
            if (!File.Exists(Paths.StatePath)) return null;
            var root = Json.ParseObject(File.ReadAllText(Paths.StatePath));
            var state = new PersistedState
            {
                SelectedId = Json.Str(root, "selectedId"),
                SmartMode = Json.Bool(root, "smartMode", true),
                AutoSwitch = Json.Bool(root, "autoSwitch", true),
                Nodes = new List<Node>()
            };

            var nodes = Json.ArrAt(root, "nodes");
            if (nodes != null)
            {
                foreach (var item in nodes)
                {
                    var obj = item as Dictionary<string, object>;
                    if (obj == null) continue;
                    var node = new Node
                    {
                        Id = Json.Str(obj, "id"),
                        Name = Json.Str(obj, "name"),
                        Endpoint = Json.Str(obj, "endpoint"),
                        Config = Json.Str(obj, "config"),
                        PreserveAllowedIps = Json.Bool(obj, "preserve", false),
                        RegionCode = Json.Str(obj, "regionCode"),
                        RegionDetail = Json.Str(obj, "regionDetail"),
                        LatencyMs = Json.Int(obj, "latency", -1),
                        JitterMs = Json.Int(obj, "jitter", 0),
                        Score = Json.Int(obj, "score", -1),
                        Reachable = Json.Bool(obj, "reachable", false)
                    };
                    string source = Json.Str(obj, "source");
                    node.Source = source == "import" ? NodeSource.Import
                        : (source == "sub" ? NodeSource.Subscription : NodeSource.Warp);
                    long ticks = Json.Long(obj, "probeAt", 0);
                    if (ticks > 0 && ticks < DateTime.MaxValue.Ticks) node.ProbedAt = new DateTime(ticks);
                    ticks = Json.Long(obj, "regionAt", 0);
                    if (ticks > 0 && ticks < DateTime.MaxValue.Ticks) node.RegionCheckedAt = new DateTime(ticks);
                    if (string.IsNullOrEmpty(node.Id)) continue;
                    if (node.Source != NodeSource.Subscription && string.IsNullOrEmpty(node.Config)) continue;
                    state.Nodes.Add(node);
                }
            }
            return state;
        }
    }
}
