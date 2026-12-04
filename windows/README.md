# 花意加速器 · Windows 版

同一条 Cloudflare WARP 免费线路 + 同一套桃井爱莉粉黑舞台界面，桌面端的独立实现。
与 Android 版共用节点清单、分流规则和地区映射，但渲染、隧道、统计全部是 Windows 原生实现。

## 它是什么

- **真实可用的 WireGuard 隧道**：向 Cloudflare 注册 WARP 免费账号（X25519 本地实现），把 `.conf` 交给 **官方 WireGuard for Windows 内核**建立隧道，不是假连接。
- **真实的数据面校验**：连上后请求 `https://www.cloudflare.com/cdn-cgi/trace`，拿到 `ip` 才算成功，并从 `colo` 解析出口地区。
- **智能 / 全局两种接管方式**：智能模式只把海外 IPv4（1208 条 CIDR）和公网 IPv6 送进隧道，国内直连；全局模式 `0.0.0.0/0 + ::/0`。
- **线路体检 + 自动换线**：ICMP 探测（失败退回 TCP 443）打分排序；连接失败自动尝试下一条线路，心跳 20 秒一次，连续 2 次失败触发换线。
- **纯自绘界面**：单窗口、无子控件，1080×760（按 DPI 缩放），自绘标题栏、竖向导航、圆形连接键。

## 构建

不需要 .NET SDK、不需要 NuGet。只要 **Visual Studio Build Tools**（提供 Roslyn `csc.exe`）和系统自带的 .NET Framework 4.8。

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

产物：`windows\build\HuayiAccelerator.exe`（约 360 KB，含图标与应用清单）。

只跑内核自检：

```powershell
windows\build\selftest.exe
```

自检覆盖 RFC 7748 的 X25519 测试向量、双方公钥推导、DH 共享密钥一致性，并会真实注册一次 WARP、构建 16 条线路、做 ICMP 体检、拼出分流配置。

## 使用

1. 运行 `HuayiAccelerator.exe`，首屏会点「安装内核」下载官方 WireGuard 客户端（约 1 分钟，会弹一次 UAC）。
2. 设置页点「以管理员重启」——建立/关闭隧道需要管理员权限，程序自身以普通权限启动。
3. 首页选「智能连接」或「全局连接」，点中间圆形按钮。
4. 想手动选线路就去节点页：一键体检 → 按延迟/质量分排序 → 点某一行选中（已连接时会询问是否重连）。

## 目录

```
windows/
  build.ps1              一键构建（csc 直编，无 dotnet）
  assets/
    foreign_ipv4.txt     1208 条海外 IPv4 CIDR（智能分流的 AllowedIPs）
    app.ico              多尺寸图标（由 Android 启动图标生成）
  src/
    Program.cs           STAThread、单实例、TLS1.2、全局异常
    app.manifest         asInvoker + PerMonitorV2 DPI
    Core/Util.cs         路径、日志、JSON、HTTP
    Core/Crypto.cs       X25519（TweetNaCl 16×16-bit limb）
    Core/Warp.cs         WARP 注册、16 条优选线路、配置生成
    Core/Prober.cs       ICMP/TCP 体检、colo→地区映射
    Core/Tunnel.cs       WireGuard 服务安装/卸载、分流改写、内核安装
    Core/AppCore.cs      连接状态机、心跳、自动换线、持久化
    Ui/Theme.cs          配色/字体/圆角/背景光
    Ui/View.cs           自绘视图基类 + 绘图工具
    Ui/MainForm.cs       窗口、标题栏、导航、托盘
    Ui/HomeView.cs       首页
    Ui/NodesView.cs      节点列表
    Ui/SettingsView.cs   设置
    Ui/Prompt.cs         提权/装内核/打开目录
```

运行数据在 `%APPDATA%\HuayiAccelerator`；隧道配置写到 `%ProgramData%\HuayiAccelerator\Huayi.conf`（WireGuard 服务以 LocalSystem 读取，必须放这里）。

## 诚实说明

- 体检只能测入口可达性和延迟。WARP 入口是 UDP anycast，不建隧道无法完成 WireGuard 握手，所以**质量分仅供参考，真实可用性以连接时的 trace 校验为准**——界面上也这么写。
- 出口地区来自 Cloudflare 的 `colo` 字段，是**最终出口**，不是入口 IP 的归属地。同一入口在不同时段可能落到不同机房。
- Windows 上隧道由官方 WireGuard 服务承载，服务名 `WireGuardTunnel$Huayi`；程序退出时会尝试卸载服务，避免残留。
- 仅支持 Windows 10/11 x64。ARM64 未验证。

## 实测记录：国内网络下 WARP 直连不可用

2026-12-04 在本机（北京联通宽带）做过完整对照实验，结论是**这不是代码问题，是网络层阻断**：

| 实验 | 结果 |
| --- | --- |
| 隧道安装、适配器 Up、路由与 DNS 下发 | 正常 |
| `wg show` 握手 | `latest handshake: none`，`0 B received`，只有 sent 在涨 |
| 5 个入口（`engage` 域名、`162.159.192.1:2408`、`188.114.97.1:2408`、`:500`、`:4500`） | 全部 0 字节回包 |
| 两个全新注册账号（含官方 `PATCH /reg/{id}` `warp_enabled=true`） | 同上 |
| 同网络 ICMP 到 `162.159.193.1` | 通，197 ms |
| 同网络 UDP `8.8.8.8:53` | 通 |
| 同网络 UDP `1.1.1.1:53` | **超时** |
| 网卡层字节计数 | 一直在收发（说明不是本机防火墙/WFP 拦截） |

`1.1.1.1:53` 超时而 `8.8.8.8:53` 正常，加上所有 WARP 入口的 UDP 握手均无回包，指向 **Cloudflare 的 UDP 在本网络被针对性阻断**。因此 WARP 免费线路在国内容器里连不通，换运营商的移动网络可能可用，需要实机验证。

程序对此的处理是**如实报错**：`cdn-cgi/trace` 必须看到 `warp=on` 才算连接成功，只拿到 IP（说明请求没走隧道）一律判失败，避免"假连接"。

要在国内可用，需要换成能承载真实节点的上游（例如导入自有 WireGuard 配置，或接 Clash/mihomo 内核跑订阅），而不是依赖 WARP 的 UDP 2408。
