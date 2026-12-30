# Antigravity 家庭组桌面用量小插件 (`agy-family-widget`)

轻量原生 Windows 桌面小组件（.NET 8 WPF + 零依赖 Node 数据桥），直接复用本机已安装的 [`agy-family`](https://www.npmjs.com/package/agy-family) CLI 凭证与统计口径，抬头即可查看主号订阅余量与家庭成员周限额进度。

![Banner](docs/05_github_agy_banner.png)

## 核心特性

- **主号总余量常驻顶部**：紧凑 2×2 进度条实时展示 `Gemini 5h / 周`、`Claude 5h / 周` 剩余百分比与重置倒计时。
- **成员周限额并排双池进度条**：自动识别服务端 `quotaGroups` 双号绑定组并合并显示；每个成员行左右并排展示 `Gemini` 与 `Claude` 两条周池进度条（与网页看板一致，再不混池），悬停可看完整限额分母，我的账号高亮置顶，绿 / 黄 / 红三色直观提示。
- **原位平滑过渡详情**：点击任意成员/绑定组行，在当前卡片内丝滑右滑切入详情（支持今日 / 近 7 天 / 本周期 / 近 30 天、双池明细、单号贡献、Tokens / 轮次 / 参考金额 / 缓存命中率、主力模型、完整 5 种端侧分布 `IDE / CLI / Orca / T3 Code / ACP` 与设备同步时间，进入详情自动静默刷新）；点击卡片外任意位置或按 `Esc` 立即切回主界面。
- **可调刷新频率**：默认每 **1 分钟**自动刷新，右上角 **`⋯` 下拉菜单 → 刷新频率** 可随时切换 `1 / 3 / 5 分钟`。
- **贴桌面 · 防 `Win+D` 消失**：事件驱动 Win32 Z-Order 管理（`WS_EX_TOOLWINDOW` + `SetWinEventHook`），平时贴桌面不挡办公窗口，按 `Win+D` 稳稳保留；右上角图钉可随时切换“置顶悬浮 / 贴桌面”。
- **三套精致主题**：右上角 **`⋯` 下拉菜单 → 主题** 一键切换并记住偏好：
  - **透明（液态玻璃）**：参考苹果 Liquid Glass 风格，对角镜面高光折射边框 + 弧面光泽层
  - **白天**：清爽浅色卡片与高对比度语义色
  - **黑夜**：深炭灰半透明磨砂风格

![三主题对比](docs/02_themes_3x4.png)

## 环境要求

- Windows 10 / 11 (x64)
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)（使用 Release 压缩包时必需）
- [Node.js](https://nodejs.org/) ≥ 22.13 且已完成 `npm i -g agy-family` 并 `agy-family join` 加入家庭组

## 快速开始

### 方式一：下载 Release 免编译运行（推荐）
1. 前往 [Releases](https://github.com/Sunnychenyu/agy-family-widget/releases) 下载 `agy-family-widget-v1.1.0-win-x64.zip`。
2. 解压到任意目录，双击 **`FamilyUsageWidget.exe`**（或 **`启动家庭组桌面插件.vbs`** 无黑框启动）。
3. 拖动卡片顶栏可自由摆放并记忆坐标；右键系统托盘图标支持显示/隐藏、置顶、同步、切换主题、开机自启与退出。

### 方式二：从源码编译
```powershell
git clone https://github.com/Sunnychenyu/agy-family-widget.git
cd agy-family-widget
dotnet build src/FamilyUsageWidget/FamilyUsageWidget.csproj -c Release
```

## 隐私与安全说明

- `bridge/usage-bridge.mjs` 仅读取本机 `agy-family` 的脱敏统计字段，**绝不输出或上传** `adminKey`、`token`、`viewKey`、看板原始 URL 或完整邮箱。
- 所有用户偏好（坐标、置顶状态、主题、周期）仅保存于本地 `%LOCALAPPDATA%\FamilyUsageWidget\settings.json`。

## 姊妹项目

- [**sub2api-codex-widget**](https://github.com/Sunnychenyu/sub2api-codex-widget)：同套 UI 风格的 Codex / Sub2API 中转站账号池桌面监控卡片（实时并发 + `5h / 7d` 窗口）。

## License

[MIT](LICENSE)
