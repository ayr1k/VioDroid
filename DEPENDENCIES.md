# 依赖与构建边界

VioDroid 是单独的 Git 仓库。桌面管理器和应用窗口基于 C#、WPF、.NET Framework 4.8。Windows 内置的 WScript.Shell 用于创建快捷方式。独立版只需本仓库。联调桌面从相邻 Violet 仓库读取固定提交，构建在隔离目录完成。测试附加样本为可选项。

## Violet 1.0.0b1 + Android 接口修复

来源为同一项目的 Violet 提交 `022aef3dc4103ed543ebf3bf43215c5e11080b6a`。

- vendor/violet.exe 由 Violet 提交 6f4b0f6ae0e2b1d4afe8174c9dc9ab5d10e64e1b 离线构建，保留进程与磁盘身份校验，SHA-256 为 `d7586e175e6fd65674b7b6b74286a5166781338216d8e24a7864905fe4804f6f`。构建与程序启动时检查摘要。此仓库保留该二进制依赖，其 Rust 源码由 Violet 原仓库维护。需要替换时在对应 Violet 工作树运行 cargo build --release --locked，审核接口与新摘要后同步更新构建脚本和 Engine.cs。
- vendor/THIRD-PARTY.txt 来自同一包，随程序分发。vendor/Viewer.cs 和 Keymap.cs 来自 Violet 桌面项目，CapturedKeys.cs 仅提取按键释放队列。本地 Viewer.cs 接入了 VioDroid 的方向与触控处理。VioDroid 不安装全局键盘钩子。
- assets/VioDroid.png 为独立蓝色标识。scripts/build-icon.ps1 将它打包为 10 种尺寸的 VioDroid.ico 和 Violet 桌面使用的 VioDroid64.png。
- 外部 QEMU 和 Bliss OS 不在发布包中。仅在用户确认启用后使用。Bliss OS 16.9.7 FOSS 的 SHA-256 固定为 `735cb962ec6bd92b62eb82a812831a38d79a0dfdf12b7973d2d0f7ab001ba68e`，与 Violet 0.9.6 的目录一致。

参考结构为 Android 开源项目的 [ResourceTypes.h](https://android.googlesource.com/platform/frameworks/base/+/refs/heads/main/libs/androidfw/include/androidfw/ResourceTypes.h)。APK 预览仅解析有界的二进制清单和 ZIP 条目，不运行 APK 内的主机代码。

## VioDroid OS 1.0

显示服务由 os/build/display.py 描述，os/build/dex.py 生成 DEX 035。仓库包含可复现的 os/display.dex 和 LF 换行的 os/guest/boot.sh，两者嵌入管理器与构建器。可用 Python 3.11+ 重建并通过 scripts/verify-os.py 检查生成物。发行版固定了基础 ISO、原始启动盘和定制成品的 SHA-256。变更服务、启动脚本或镜像布局时应重新审查并同步更新成品摘要。

客户端依赖 Windows 本机 AF_UNIX 支持和 .NET Framework 4.8。客体依赖指定 Android 13 系统的 app_process、系统内部接口和 shell 权限。实际 ROM 权限、显示能力和图形驱动需实机验证。底层数据传输使用本地 virtio 串口，直接传输未压缩的 RGBA，带宽仍可能限制多窗口帧率。VirGL 仅加速支持的客体图形路径。

可选的 VioletDesktop.exe 从上述固定提交的 desktop、src/catalog.json 及 scripts/build.ps1 构建，额外加入 integration/VioDroidPage.cs 与 integration/VioContract.cs。独立仓库不携带完整 Violet 源码。构建脚本不更新用户安装目录或相邻工作树。

## 可选组件

联调包使用独立的 VioDroid 子目录及单独固定摘要的引擎。SDK 仅含接入源码、协议和桌面构建测试脚本，主项目源码单独维护。应用安装只检测系统已经提供的原生转译能力和 ABI，不下载或重新分发 ARM 翻译层。ARM 应用实际兼容性及联合分发授权仍待确认。程序未做 Authenticode 签名。公开版编译时使用 --remap-path-prefix 将本机用户目录替换为 /build。
