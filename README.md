<h1 align="center">
  <img src="assets/VioDroid64.png" alt="" width="72" /><br />
  VioDroid
</h1>

<p align="center"><strong>把 Android 应用开在 Windows 桌面上。</strong></p>

<p align="center">
  <a href="https://github.com/ayr1k/VioDroid/releases/tag/v1.1.8"><img src="https://img.shields.io/badge/Windows%20x64-1.1.8-286BE6?style=flat-square" alt="Windows x64 · VioDroid 1.1.8" /></a>
  <a href="os/README.md"><img src="https://img.shields.io/badge/VioDroid%20OS-1.0%20R5-3549AD?style=flat-square" alt="VioDroid OS 1.0 R5" /></a>
</p>

<p align="center">
  <a href="https://github.com/ayr1k/VioDroid/releases/download/v1.1.8/VioDroid-1.1.8-windows-x64.zip">下载 Windows 版</a> ·
  <a href="USER-GUIDE.md">使用指南</a> ·
  <a href="https://github.com/ayr1k/Violet">Violet 一键配置</a> ·
  <a href="https://github.com/ayr1k/VioDroid/releases">版本发布</a>
</p>

## 界面预览

<p align="center">
  <a href="docs/images/manager.png"><img src="docs/images/manager.png" alt="VioDroid 管理器的应用列表、运行状态与桌面快捷方式" width="760" /></a>
</p>

截图来自 VioDroid 1.1 的演示环境。点击可放大。

## VioDroid 可以做什么

VioDroid 让多个应用共享一个后台 Android 13 环境。安装 APK 后，可以在管理器中打开应用，也可以创建带蓝色角标的桌面快捷方式，之后双击图标直接打开。

- **独立应用窗口**。可同时打开最多三个窗口，竖屏和横屏应用使用对应的窗口方向。遇到副屏兼容问题时，可以为该应用启用 Android 主屏兼容窗口。
- **Windows 输入与文件互通**。支持键鼠操作、Windows 输入法、文本粘贴，以及向独立窗口拖入文件。文本和文件互通按需开启。
- **托盘与后台运行**。支持登录时自动启动，以及无窗口时按设置暂停 Android。再次打开应用时可恢复运行。
- **应用管理**。查看 APK 的包名、版本和架构，在同一界面打开、停止或卸载应用，也可在 Violet 中完成常用操作。

## 安装与开始使用

| 方式 | 步骤 |
| --- | --- |
| 使用 Violet | 在 [Violet 1.0.0](https://github.com/ayr1k/Violet/releases/tag/v1.0.0) 侧栏打开「VioDroid → 一键下载并配置」。Violet 会验证管理器并准备 QEMU 和 Android 镜像。 |
| 独立使用 | 下载 [Windows x64 便携包](https://github.com/ayr1k/VioDroid/releases/download/v1.1.8/VioDroid-1.1.8-windows-x64.zip)，解压后运行 `VioDroid.exe`。点击「启用 VioDroid」，选择 QEMU 和指定的 Bliss OS 16.9.7 FOSS ISO。 |

两种方式均需要 Windows x64、.NET Framework 4.8 和已启用的 Windows 虚拟机监控程序平台。新环境默认离线，可在「环境设置」开启联网。独立包未附带 QEMU 或 Bliss OS，Windows 程序未做 Authenticode 签名。下载后可查看 [SHA-256 校验清单](https://github.com/ayr1k/VioDroid/releases/download/v1.1.8/VioDroid-1.1.8-SHA256SUMS.txt)。

环境就绪后，点击「安装 APK」或将 APK 拖进管理器。在应用列表选择「打开」或「添加到桌面」。独立窗口和 ARM 应用的兼容性因应用而异，依赖 Google 服务的应用也可能受限。

## 1.1.8 的键盘与文本输入

**VioDroid OS 1.0 R5** 修复了 Android 键盘事件时间戳，并接入 Windows 输入法和文本粘贴。点击应用输入框后可直接打字。用 **Ctrl+V** 粘贴 Windows 文本，首次使用时按提示允许文本互通。部分应用可用 **Ctrl+Shift+V** 或 **Shift+Insert**。

已使用旧版 1.1.8 测试包的用户，也需要升级 Android 运行环境。备份后先从托盘选择「停止环境并退出」，覆盖程序时保留 `images` 和 `runtime`，再打开管理器选择「升级运行环境」。原应用数据盘会保留。

## 文档与项目

| 入口 | 内容 |
| --- | --- |
| [使用指南](USER-GUIDE.md) | 独立安装、旧版升级、窗口兼容性、快捷键与系统恢复 |
| [VioDroid OS](os/README.md) | Android 系统来源、定制构建与校验 |
| [接口协议](CONTRACT.md) · [依赖说明](DEPENDENCIES.md) | Violet 接入、本地协议、引擎与第三方组件 |
| [构建时验证记录](VALIDATION.md) | 离线回归、Windows 集成检查与各版本的验证范围 |
| [Violet](https://github.com/ayr1k/Violet) | Android 和 Linux 虚拟机管理器，提供 VioDroid 的下载、配置和应用列表 |
| [反馈问题](https://github.com/ayr1k/VioDroid/issues) | 报告 APK 安装、应用窗口或 Windows 互通问题 |
