# 花意加速器 · Windows 版 v2.2

桃井爱莉粉黑舞台界面 + **mihomo 内核**。默认走**自带免费线路**（WARP over MASQUE），
不需要订阅、不需要买节点；有服务商订阅也可以贴进来换成自己的节点。

## 为什么不是 v1 的 WARP WireGuard

v1 用 Cloudflare WARP 的免费 WireGuard 节点。2026-12-04 在本机（北京联通宽带）实测：

- 隧道装得上、网卡 Up、路由和 DNS 都正确下发，但 `wg show` 永远是 `latest handshake: none`、`0 B received`
- 五个入口（`engage` 域名、`162.159.192.1:2408`、`188.114.97.1:2408`、`:500`、`:4500`）全部零回包
- 换两个全新注册账号（补上官方 `PATCH /reg/{id}` 的 `warp_enabled=true`）结果不变
- 同网络 ICMP 到 `162.159.193.1` 通（197 ms）、UDP 到 `8.8.8.8:53` 通、**UDP 到 `1.1.1.1:53` 超时**

结论：Cloudflare 的 UDP 在这条网络上被针对性阻断，**WireGuard 那条路走不通**，不是客户端的问题。

## 现在的连接方式：WARP over MASQUE（TCP 443）

同一套 WARP 服务还有一条基于 **HTTP/3 MASQUE over TCP 443** 的入口，SNI 是
`consumer-masque.cloudflareclient.com`。这条路没有被墙，实测在同一台机器上直接可用：

```
系统代理/内核 7890（mihomo，rule 模式）→ socks5 127.0.0.1:18086（usque）→ MASQUE/TCP 443 → WARP 出口
```

实测记录（2026-12-04，本机直连）：

| 项目 | 结果 |
| --- | --- |
| `cdn-cgi/trace` | `warp=on`，出口 IP 变成 `2a09:bac1:…`（SJC）/ `104.28.208.150`（LAX） |
| google / youtube / github / x | 204 / 200 / 200 / 200，单次 1.6–3.8 s |
| 吞吐 | 58–202 KB/s（免费线路，能刷网页，别指望 4K） |
| 百度直连对照 | 0.09 s（智能模式下 CN 走 DIRECT，不进隧道） |

免费，不用注册账号（程序首次安装时自动 `usque register --accept-tos` 注册一个 WARP 设备），
也不用订阅。慢是慢，但它是真的通。

## 它是什么

- **两条线路来源**：自带免费线路（WARP MASQUE）/ 自己的 Clash 订阅，设置页一键切换。
- **免费线路只开系统代理**：不建 TUN、不改路由（最坏情况是没加速，不会把整机网络掐掉）；订阅线路才用 `Huayi` TUN 全量接管。
- **真实连通校验**：连接前后各请求一次 `cdn-cgi/trace`，出口 IP 必须变化才算连上；**验通之前绝不开系统代理，失败立即撤代理并停内核**。
- **不会留死代理**：心跳连续 2 次失败→先撤系统代理再换线；退出/崩溃/`ProcessExit` 都会还原代理；启动时还会清理上次强杀留下的残留。
- **常驻锚点**：usque 空闲会拆隧道、下次请求再握手 2–4 秒（并发全超时）。内核里挂一条常驻 keep-alive 连接把隧道钉住，实测并发 4 路可用。
- **智能 / 全局**：一律 `mode: rule`。智能 = 国内域名/`GEOIP,CN` 直连、其余走节点；全局 = `MATCH,节点选择`。**不再使用 mihomo 的 `mode: global`**（它会绕过规则直连，等于断网）。
- **体检走内核**：`/proxies/{name}/delay`，测的是通过该节点的真实延迟。
- **自动换线**：心跳 20 秒一次，连续 2 次失败切下一条。
- **纯自绘界面**：单窗口、无子控件，1080×760（DPI 缩放），自绘标题栏、竖向导航、圆形连接键。

## 构建

不需要 .NET SDK、不需要 NuGet。只要 **Visual Studio Build Tools**（提供 Roslyn `csc.exe`）和系统自带的 .NET Framework 4.8。

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

产物：`windows\build\HuayiAccelerator.exe`（约 390 KB）。

## 使用

1. 运行 `HuayiAccelerator.exe`，设置页点「安装内核」：下载 mihomo（21 MB）+ usque（13 MB）。
2. 回首页点圆形按钮即可用免费线路——**系统代理模式，不需要管理员权限**。
3. 出口 IP 变化后显示「已连接」，此时浏览器/客户端走系统代理；国内站点仍直连（百度实测 0.07 s）。
4. 想更稳更快：设置页「我的订阅」→ 填 Clash 订阅链接 → 订阅线路走 TUN，需要点「以管理员重启」。

## 目录

```
windows/
  build.ps1              一键构建（csc 直编，无 dotnet）
  assets/
    app.ico              多尺寸图标
  tools/
    WarpProbe.cs         WARP 注册探针（诊断用，不参与打包）
    EngineProbe.cs       引擎探针（engineprobe.exe warp [tun]）
  src/
    Program.cs           STAThread、单实例、TLS1.2、全局异常
    app.manifest         asInvoker + PerMonitorV2 DPI
    Core/Util.cs         路径、日志、JSON、HTTP
    Core/Engine.cs       mihomo + usque 的下载/启动/配置生成/API
    Core/AppCore.cs      连接状态机、心跳、自动换线、持久化
    Core/Tunnel.cs       提权与网络清理
    Core/Warp.cs         WARP 注册（诊断用）与节点模型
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
- `mihomo\` mihomo、`config.yaml`、`core.log`、`engine.txt`（线路来源）
- `usque\` usque、`config.json`（WARP 设备）、`usque.log`

## 诚实说明

- 订阅必须是 **Clash 格式**（含 `proxies:`），v2ray base64 订阅会明确报错而不是静默空列表。
- 免费线路的延迟和带宽取决于 Cloudflare 到本地的链路，晚高峰会更慢，个别站点（如 youtube）偶发握手失败，重试即可；这是 WARP 免费档的客观上限，不是本地配置问题。
- 系统代理只覆盖走 WinINET/系统代理的程序（Chrome/Edge、大部分桌面客户端）；不认系统代理的程序（部分 Electron/游戏）需要订阅线路 + TUN。
- 智能模式的 `GEOIP,CN` 依赖 `geoip.metadb`；下载失败会自动去掉该规则（退化全局），不会导致内核起不来。
- 仅支持 Windows 10/11 x64。
## 免费线路：两个入口（v2.3）

Cloudflare 的 MASQUE 入口共试了 13 个地址，实测只有 `162.159.198.2` 和 `162.159.199.2` 会回包，其余（198.3/198.4/199.3/200.2/192.2/204.2 等）全部超时。所以节点页现在是**两条免费线路**：

- `WARP 免费线路 · 入口 01` → 162.159.198.2（SOCKS 端口 18086）
- `WARP 免费线路 · 入口 02` → 162.159.199.2（SOCKS 端口 18087）

两个入口同时在线，`自动选择` 组按 url-test 择优；心跳连续失败会自动换到另一条入口，而不是直接断线。每个入口有独立看门狗（CONNECT 探活，连续 3 次失败才重启），避免误杀。

坦白说：WARP 免费线路在国内本身抖动大（实测经 7890 的 trace 成功率 60%~70%，YouTube 偶发 TLS 握手超时），换成双入口主要提升的是**掉线时的可用性**，不是带宽天花板。
