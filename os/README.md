# VioDroid OS 1.0 R5 · Android 13 x86_64

## 在本地生成系统

普通使用请在 VioDroid 里选择「启用 VioDroid」或「升级运行环境」。管理器内置与下方工具相同的生成逻辑，无须先手动构建。独立构建器可供离线准备和逐字节复核，要求 Windows x64 和 .NET Framework 4.8。

从 Violet 镜像中心准备 Bliss OS 16.9.7 FOSS 的指定 ISO。请在输出位置预留至少 2.3 GiB，选择不存在的目标文件。PowerShell 示例假设工具和原版 ISO 位于同一目录。

```powershell
.\VioDroidOSBuilder.exe .\Bliss-v16.9.7-x86_64-OFFICIAL-foss-20241011.iso .\VioDroidOS-1.0-Bliss-v16.9.7.iso
Get-FileHash .\VioDroidOS-1.0-Bliss-v16.9.7.iso
```

| 文件 | 字节数 | SHA-256 |
| --- | ---: | --- |
| Bliss 原版 | 2342518784 | 735cb962ec6bd92b62eb82a812831a38d79a0dfdf12b7973d2d0f7ab001ba68e |
| VioDroid OS 1.0 | 2351032320 | dda19d8afe7e99f3583d1af579d193961e2246dd5d3261c5eb04a7705df631ba |
| VioDroid OS 1.0 R2 | 2351032320 | a4fa0f82bc0296e35dfdf5843eeb85a7cd2edacb18088cd6c5b1eb8cd6754d89 |
| VioDroid OS 1.0 R3 | 2351034368 | ab1b7a3f48543633296d623f547f28661fe3a7b72266f92b79527f632e7903f6 |
| VioDroid OS 1.0 R4 | 2351034368 | 216043939d9f52d8219f8397ccb6b686fdaece12d674a4f9793ae28e50261c09 |
| VioDroid OS 1.0 R5 | 2351034368 | 35290a7c2023a242325e78a24381d8179d30e75e468d73284920c5e1583841a8 |

也可选择已校验的 VioDroid OS 0.5、1.0 初版、R2 或 R3 镜像作为输入。生成器使用原始压缩启动盘重新创建定制段，复写两个目录记录，避免反复叠加旧服务。完成后可在本版管理器里选择输出的 ISO。管理器会校验其摘要并复制进独立环境。原版镜像、QEMU 和用户数据都不随构建工具分发。部署到其他机器时也请使用自己的可信基础镜像。

## 系统构成

这是基于现有 Android 13 发行版的定制启动镜像。保留原版内核、system.efs 和 Android 框架。使用 Violet 引擎的直接内核引导、私有数据盘和 virtio 通道。仅支持通过 VioDroid 运行。直接挂到普通虚拟机、写入 U 盘或独立安装到实体机都缺少必要的运行时初始化。

生成器核对 ISO、原 initrd 和启动脚本布局，把定制的 /init、viodroid-boot.sh 和 viodroid.dex 作为 newc 段追加到启动盘，同时更新主目录和 Joliet 的文件位置、长度与卷大小。开机时固定版本的 Violet 引擎再加入当前数据盘的初始化逻辑。专用脚本在挂载数据盘后将服务和显示端放入临时 init 目录。系统启动完成时设置动画、休眠和可调整窗口策略。磁盘中的 Android 设置会保留。

Windows 管理器启动时核对客体显示程序摘要。首个应用请求会通过本地视频端口唤起 app_process，等待 VD10 版本、三个显示槽和 RGBA、触控、按键能力握手。每个窗口对应一个 VirtualDisplay 和一个 ImageReader，按实际行跨度传输 RGBA，输入事件绑定到显示屏 ID。关闭最后一个窗口会断开显示连接。没有 TCP 或 ADB 监听端口。多个应用仍共用 Android 用户、剪贴板和下载目录。

## 复核与边界

在完整源码目录以 Python 3.11 或更高版本执行以下命令。第一条重新生成 DEX，第二条借助 Windows tar.exe 从成品中提取并检查启动盘。

```powershell
python -B os/build/display.py
python -B scripts/verify-os.py .\dist\VioDroidOS-1.0-Bliss-v16.9.7.iso
```

本版已验证静态结构、摘要和可重复构建。实机观察到磁盘初始化和控制端口配置。Android 运行时加载、系统权限、显示服务握手及真实多应用交互仍待开机验收。尚未从 AOSP 重新编译或裁剪系统分区。当前不能据此估计内存降低幅度。

## R2 显示协议

VD10 能力位 8 表示支持帧边界错误码及备用格式。配置消息中的负密度指定 RGBX，客体将绝对值传递给 Android。每个完整像素包由字节数、行距和原始数据组成。每次向设备写入最多 32768 字节，Windows 端按帧长度循环读取。发送像素后发生异常时，连接必须关闭，避免把新响应误解为像素。

| 服务码 | 阶段 |
| --- | --- |
| -11 | 图像读取器不支持当前操作或像素格式 |
| -12 | 获取最新图像 |
| -13 | 读取平面、缓冲区或行距 |
| -14 | 复制像素 |
| -15 | Android 接口链接失败 |
| -16 | 创建图像读取器 |

从仓库根目录运行 python -B scripts/test-frame-dex.py 可离线检查帧方法的指令和异常表。测试模拟 Android 接口，仍需在 ART 和设备上验证。

## R3 显示协议

VD10 能力位 16 与位 8 同时置位时可使用 PRIVATE 读取器。正密度加 1024 表示请求 GPU 采样，客体在配置屏幕前减去 1024。只在 Android 明确报告生产格式为 0x2 时尝试 RGBX。R3 在获取图像时遇到不支持的操作，或无法读取平面、复制像素时，允许转到 PRIVATE。不会抓取主屏。硬件缓冲区由 Android 转成 ARGB_8888 软件位图，发送前释放临时资源。转换可能增加处理开销。

普通帧沿用原布局。PRIVATE 成功帧在行距后增加一个 32 位的缓冲区格式值。空响应仍为 0。捕获错误用三个整数返回，依次为 -30、服务码和格式编号。编号 0 表示未知。仅从系统的输出格式错误文本中提取限定长度的十六进制数字，不传输异常原文。

| 服务码 | 阶段 |
| --- | --- |
| -11 | 获取图像时发生 UnsupportedOperationException |
| -13 / -14 | 读取平面或复制数据，包括对应阶段不支持的操作 |
| -20 | 等待缓冲区就绪 |
| -21 | 获取 HardwareBuffer |
| -22 | 导入硬件位图 |
| -23 | 转为 ARGB_8888 |
| -24 | 复制位图像素 |

## R5 键盘和文本

按键带有 Android uptime、键盘来源、修饰键和目标显示 ID。能力位 64 表示支持指令 6，参数为 UTF-8 字节数（1 至 65536）、粘贴方式（0 为粘贴键，1 为 Ctrl+V）、保留位 0。紧随请求头发送等长字节。服务按顺序写入系统剪贴板并向该显示屏注入按下和松开。返回 1 代表系统接受输入，不保证应用允许粘贴。

## R4 同步与画面恢复

在本镜像的 Android 13 框架中，SurfaceImage.getFence 在原生文件描述符为 -1 时返回空 SyncFence。空对象的 isValid 和 await 都会返回 false。R4 仅在 isValid 为真时调用有界等待。等待超时返回 -20，同步接口读取异常返回 -25。两者都会尝试通过 Android 图形框架从该窗口的 Surface 取回画面。不会直接读取还在写入中的缓冲区。

握手位 32 表示支持 Surface 读回。VD10 的操作 2 保留原始五整数结构。参数 a 为 0 时走常规路径，为 1 时有新图像才调用读回，为 2 时即使没有新图像也尝试读取该窗口的上一次提交。读回由固定镜像中 PixelCopy 使用的 HardwareRenderer.copySurfaceInto 执行。仅返回成功的位图，未确认应用归属时仍丢弃画面。界面静止时不重复请求同一帧。首帧期间的无数据响应沿用首帧等待期限。

| 服务码 | 阶段 |
| --- | --- |
| -25 | 读取同步对象或等待操作异常 |
| -26 | 准备窗口 Surface 或目标位图 |
| -27 | 调用图形系统读回失败 |
| -28 | 系统读回接口不可用 |
| -31 至 -35 | 对应系统复制结果 1 至 5，分别为未知、超时、无数据、来源无效、目标无效 |

可使用 python -B scripts/verify-framework.py framework.jar 复核固定镜像的 Android 框架分支。运行 python -B scripts/test-frame-dex.py --r3 r3-original.dex 可对比空同步对象用例，R3 的 display.dex 可以从本地 v1.1.6 获取。Android 系统文件不随源码包分发。
