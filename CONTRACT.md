# Violet 1.0 接入 VioDroid · 本地接口 v1

VioDroid 1.1。Violet 1.0.0b1 已提供本地接入，独立管理器使用修复后的配套引擎。下文的旧版联调构建基线为 Violet 0.9.6-dev，提交 022aef3dc4103ed543ebf3bf43215c5e11080b6a。协议号独立于产品版本，本版仅实现协议 1。

## Violet 1.0.0 首次配置

本地命令 --setup-status 检查环境。返回 0 表示已就绪，2 可首次配置，3 需要在管理器中检查，4 代表管理器在运行，其余为错误。仅在返回 2 时使用 --prepare-local "指定原版 ISO 路径" "QEMU 路径"。管理器重新获取独占锁，核对空环境，验证镜像，按默认设置生成 R5，不自动开机。这两个命令不经对外管道转发。

## Violet 1.0.0b1 R3

VioDroid 1.1.8 将 shortcut 加入 capabilities。管理器在线时，收到请求后验证当前磁盘、应用和可启动状态，写入桌面并通知 Windows 后才返回 accepted。写入失败返回 shortcut-error。离线时，Violet 仅调用已关联且指纹匹配的 1.1.8 及以上程序，使用 --shortcut <包名> <盘 ID>。管理器检查磁盘和缓存，不启动 Android。退出码 0 为完成，2 为过期，其余为失败。

## Violet 1.0.0b1 R2

正式桌面接入使用 Violet 仓库自带的管理页。协议号仍为 1。状态回复增加可空布尔值 startup，capabilities 增加 startup-on 和 startup-off。两个请求均不接受路径、参数或包名，只调整当前管理器自己的用户登录项。状态未提供时客户端禁用开关。修改失败返回 startup-error。离线更改要求用户预先关联的程序及配套引擎指纹一致且版本支持静默启动。Windows 登录使用 --autostart，重复实例不会转发这个参数，也不会抢占前台。

## 旧版联调包集成方式

1. 在 Violet 的 WPF 桌面工程中编译 integration/VioContract.cs 和 integration/VioDroidPage.cs。后者扩展 Shell，侧栏添加 VioDroid，页面编号 11。HostChecks.cs 仅供测试。
2. 主程序目录保留自身的 VioletDesktop.exe、violet.exe。将完整的 VioDroid 独立版内容放入子目录 VioDroid，包含 VioDroid.exe、它自己固定版本的 violet.exe、第三方说明和校验清单。两套引擎分开升级，Violet 无须直接访问 VioDroid 的数据盘、QMP 或 Android 命令通道。
3. 安装程序更新前先查询状态。若管理器在线，提醒用户从托盘停止环境并退出，直到子目录不再被占用。stop 只停止 Android。保留 %LOCALAPPDATA%\VioDroid 和用户选择的 QEMU。卸载前提供「停用 Windows 集成并退出」，移除程序文件时默认保留用户数据。
4. 联调包根目录的 portable.flag 使普通 Violet 实例使用便携目录。VioDroid 仍使用当前用户的独立数据。测试升级前请关闭其他版本并备份。

在 SDK 根目录运行以下命令。构建脚本将指定 Git 提交解包到临时目录，校验导航位置、页面编号和构建入口，生成 dist/VioletDesktop.exe。不会改写 Violet 工作树。实际 1.0 若更改页面结构，请手动移植上述两个文件并重新运行测试。

```powershell
.\scripts\build-host.ps1 -Violet C:\src\Violet
.\scripts\test-host.ps1
# 候选版可显式选择已审核的完整提交
$ref = git -C C:\src\Violet rev-parse HEAD
.\scripts\build-host.ps1 -Violet C:\src\Violet -Revision $ref
```

## Windows 传输

双向命名管道 VioDroid-api1-<用户 SID>-<Windows 会话 ID>。访问控制限定当前用户，客户端使用 Identification。每个连接只发送一个请求并读取一个响应。消息为四字节小端长度加严格 UTF-8 JSON，长度限制 1 到 4096 字节。连接默认等待 400 ms，读整个消息最多 2400 ms，写入最多 2000 ms。超时后不要自动重放已写入的请求。请求 ID 只用于关联响应，不提供重放去重。

```json
{"protocol":1,"id":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","action":"open","package":"org.example.notes","disk":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}
```

| action | 参数与语义 |
| --- | --- |
| status | 只读取状态，不启动客体 |
| show | 显示管理器 |
| start | 启动或唤醒并同步目录，未配置时弹出设置 |
| stop | 请求关机，运行时仍由用户确认 |
| install-picker | 在管理器中弹出文件选择器，不能传入文件路径 |
| shortcut | 必填 package 与 disk，创建或刷新桌面快捷方式 |
| open | 必填 package 与 disk，应用必须在当前目录内且可启动 |

其他操作不得携带 package 或 disk。id 是 32 位无连接符 GUID，disk 是 32 位小写十六进制。拒绝未知动作、任意客体命令、未验证的包名及过期磁盘。冷启动只调用固定子目录中主版本为 1 的组件。支持无参数、--start、--stop、--install-picker、--open <包名> <盘 ID>。Windows 文件关联独立使用 --install <APK 路径>，需要用户确认。SDK 不提供静默卸载或静默关机。

## 状态和应用目录

响应返回 protocol、id、code。成功时还包括 version、state、busy、disk、windows、catalog、capabilities。ok 是状态查询成功，accepted 表示请求已交给管理器，尚未保证执行成功。其他代码包括 busy、invalid、version、stale-disk、not-found。遇到 stale-disk 或 not-found 时重新同步，禁止把旧请求改绑到新磁盘。

状态包括 loading、unconfigured、upgrade-required、starting、ready、paused、stopped、faulted、exiting。管理器未连接时状态未知。页面可见时每五秒查询一次，离开页面停止轮询。确认完成需重新读取状态与目录，或检查管理器的错误提示。

%LOCALAPPDATA%\VioDroid\catalog-index.json 的 schema 为 1，disk 标记所属环境，revision 标记一次目录更新。兼容没有 schema 的旧版索引，拒绝未知版本。apps-<disk>.json 为同目录只读快照，上限 16 MiB。字段为 Package、Label、Icon、Launchable。图标是 Base64 PNG。管理器先原子发布列表，再替换索引。离线目录仅供浏览，启动仍需复核。

## 联合发布前

冻结 Violet 1.0 的安装路径、组件摘要和页面编号。分别验证未安装、首次启用、旧版升级、并发打开、拒绝关机、取消安装、管理器离线、系统启动失败和卸载保留数据。需补齐真实 Android 三应用、系统权限、输入、声音、第三方转译授权和签名验收。
