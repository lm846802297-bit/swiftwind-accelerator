# 花意加速器 · Windows 版 v2

桃井爱莉粉黑舞台界面 + **mihomo 内核**（订阅节点 + TUN 全局接管）的 Windows 桌面客户端。

## 为什么换内核

v1 走 Cloudflare WARP 的免费 WireGuard 节点。2026-12-04 在本机（北京联通宽带）实测：

- 隧道装得上、网卡 Up、路由和 DNS 都正确下发，但 `wg show` 永远是 `latest handshake: none`、`0 B received`
- 五个入口（`engage` 域名、`162.159.192.1:2408`、`188.114.97.1:2408`、`:500`、`:4500`）全部零回包
- 换两个全新注册账号（补上官方 `PATCH /reg/{id}` 的 `warp_enabled=true`）结果不变
- 同网络 ICMP 到 `162.159.193.1` 通（197 ms）、UDP 到 `8.8.8.8:53` 通、**UDP 到 `1.1.1.1:53` 超时**
- 网卡层字节计数一直在收发，排除本机防火墙/WFP 拦截

结论：Cloudflare 的 UDP 在这条网络上被针对性阻断，WARP 免费线路在国内不可用，不是客户端的问题。

v2 因此把连接层换成 **mihomo**：节点来自你自己的订阅，内核负责 TUN、DNS、分流、延迟测试，界面保持不变。

## 它是什么

- **真实隧道**：mihomo 创建 `Huayi` TUN 网卡，接管系统流量；关闭时进程退出、网卡与路由自动回收。
- **真实连通校验**：连接前后各请求一次 `cdn-cgi/trace`，出口 IP 必须变化才算连上，杜绝"假已连接"。
- **节点来自订阅**：粘贴 Clash 订阅链接或 YAML，节点定义原样内联进配置（不自己解析 YAML，避免把 emoji/引号弄坏）。
- **体检走内核**：一键体检调用 mihomo 的 `/proxies/{name}/delay`，测的是**通过该节点的真实延迟**，不是 ICMP。
- **智能 / 全局**：智能模式按 `GEOIP,CN,DIRECT` 分流（规则库下载不到时自动退化为全局），全局模式全量走节点。
- **自动换线**：心跳 20 秒一次，连续 2 次失败切到下一条可用节点。
- **纯自绘界面**：单窗口、无子控件，1080×760（DPI 缩放），自绘标题栏、竖向导航、圆形连接键。

## 构建

不需要 .NET SDK、不需要 NuGet。只要 **Visual Studio Build Tools**（提供 Roslyn `csc.exe`）和系统自带的 .NET Framework 4.8。

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

产物：`windows\build\HuayiAccelerator.exe`（约 390 KB）。

## 使用

1. 运行 `HuayiAccelerator.exe`，设置页点「安装内核」下载 mihomo + wintun（约 21 MB，需要一次 UAC）。
2. 同一页「订阅链接」里粘贴 Clash 订阅链接（或直接粘贴 YAML），保存后会自动读取节点。
3. 点「以管理员重启」——创建 TUN 需要管理员权限。
4. 回首页点圆形按钮连接；节点页可一键体检、手动选节点。

## 目录

```
windows/
  build.ps1              一键构建（csc 直编，无 dotnet）
  assets/
    app.ico              多尺寸图标
  tools/
    WarpProbe.cs         WARP 注册探针（诊断用，不参与打包）
    EngineProbe.cs       mihomo 引擎探针（诊断用）
  src/
    Program.cs           STAThread、单实例、TLS1.2、全局异常
    app.manifest         asInvoker + PerMonitorV2 DPI
    Core/Util.cs         路径、日志、JSON、HTTP
    Core/Engine.cs       mihomo 下载/启动/配置生成/API（节点、延迟、流量、模式）
    Core/AppCore.cs      连接状态机、心跳、自动换线、持久化
    Core/Tunnel.cs       WireGuard 相关（v1 遗留，仅保留提权与清理）
    Core/Warp.cs         WARP 注册（v1 遗留，诊断用）
    Core/Prober.cs       trace 查询、colo→地区映射
    Ui/Theme.cs          配色/字体/圆角/背景光
    Ui/View.cs           自绘视图基类 + 绘图工具
    Ui/MainForm.cs       窗口、标题栏、导航、托盘
    Ui/HomeView.cs       首页
    Ui/NodesView.cs      节点列表
    Ui/SettingsView.cs   设置
    Ui/Prompt.cs         提权/装内核/订阅输入框/进度窗
```

运行数据在 `%APPDATA%\HuayiAccelerator`：

- `state.json` 节点与选择
- `huayi.log` 界面日志
- `mihomo\` 内核、`config.yaml`、`sub.yaml`、`core.log`

## 诚实说明

- 订阅必须是 **Clash 格式**（含 `proxies:`），v2ray base64 订阅会明确报错而不是静默空列表。
- 智能模式的 `GEOIP,CN` 依赖 `geoip.metadb`；安装时下载失败会自动去掉该规则（退化为全局），不会导致内核起不来。
- 节点质量取决于你的服务商，程序只负责如实测量与展示。
- 仅支持 Windows 10/11 x64。
