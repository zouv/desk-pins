# ARCH 分册 · 托盘 / 启动 / 通信 / 附着 / 提醒（shell）

> 由 ARCHITECTURE.md §0.5 路由进入；小节号与总览一致（§2 入口 / §3 链路 / §4 契约 / §7 坑）。按函数名定位，改结构即同步。

## 2. 任务 → 入口

| 任务 | 入口 |
|---|---|
| 启动 / 单实例 / 命令行 | Program.Main、ApiService.Identity / Client、AppHost.BeginSessionEnding / CancelSessionEnding |
| 新建 / 显隐 / 托盘 | AppHost.Start / New / Sync / ToggleAll / ShowAllNotes / BuildTray / BuildTrayMenu / SetHidden / ToggleManage |
| 外部工具触发操作（管理界面 / 新建 / 显隐全部） | AppHost.Messages（DeskPins.Control）、ToggleManage / New / ToggleAll |
| 定时 / 休眠恢复 | NoteLibrary.Tick / NextDue、RepeatSchedule.Next、AppHost.Schedule / Tick |
| 附着显隐 | AppHost.UpdateAttachments / EnsureAttachmentHook、AttachWindow |
| 插件 / 通信 / 设置 | ApiService.Execute / AddMenus、AppHost.ReceiveLoop / Send / ApplySettings |

## 3. 重点链路

- 计时器按最近到期时间唤醒，不做秒级常驻轮询；系统恢复事件重新计算错过的提醒。附着使用 WinEvent object hook + EVENT_SYSTEM_FOREGROUND hook 与 180 ms 合并。UpdateAttachments 记录最近一次非 DeskPins 的前台窗口 lastExternalForeground，并只对 Native.Windows() 中 Handle 等于该活跃目标的窗口做通配符匹配；因此目标未激活、最小化、隐藏或关闭时 attachedVisible 不包含便签，NoteEligible 会隐藏窗口；焦点切到 DeskPins 自身窗口时保留 lastExternalForeground，避免点击附着便签或打开管理器导致便签立即消失。AttachWindow 列表通过搜索框按标题 / 类名过滤，Relative 模式基于当前活跃目标窗口重算偏移。OwnsWindow 必须把当前进程的所有窗口（包含 AttachWindow / LinkEditorWindow 等对话框和 Timed 弹框）视为自有窗口，可用 Native.IsOwnProcessWindow 按 PID 判断；否则打开附着对话框时对话框句柄会顶替 lastExternalForeground，附着便签立即隐藏并使对话框内的“分离”也无法完成。已附着便签的右键菜单在“修改附着…”下直接提供 Detach 项，点击即事务清空 Attachment 并 UpdateAttachments，不必进入对话框。
- 系统注销 / 关机：AppHost 的隐藏 HwndSource 与每个 NoteWindow 都监听 `WM_QUERYENDSESSION` / `WM_ENDSESSION`；查询阶段只置 `SessionEnding` 并 FlushAll + SaveCatalog，确认结束阶段在 Dispatcher 上 Exit，取消阶段清除标志。会话结束期间的窗口 Closing 只保存，不调用 CloseNotes。
- AppHost.ToggleAll / ShowAllNotes 共用 visibilityChanging 重入保护。隐藏关闭活动便签时，下一张便签的 Activated 不会借 ClickMakesVisible 撤销本次隐藏。
- 全局隐藏时，`Sync` 把符合显示条件的 `NoteWindow` 移入 `hiddenWindows` 缓存并 `Hide()`，复显时移回 `Windows` 直接 `Show()`；`Windows` 仍只包含当前可见窗口。状态变化 / 删除由 `Sync` 清理缓存，语言切换、恢复备份和退出需同时处理缓存。没有可见便签但仍有 Stack 时，`Sync` 会在全局显示状态下显示 `StackDockWindow` 并调用 `Native.RaiseNoActivate(stackDock)` 前置，避免“显示 / 隐藏全部便签”快捷键只露出空桌面；存在可见便签时不额外抢前置，保持聚焦便签触发 `BringStacksForward` 的原有行为。

## 4. 接口契约

- 网络：CArchive 长度帧 + UTF-8 `#sticky` 属性；最大 16 MiB。包含内容、颜色、位置、回复端口；原版 Unicode 与 FORM 等高级字段仍待核验。
- IPC：按数据目录和当前用户 SID 派生的 Named Pipe，仅当前用户访问；支持部分 Stickies 风格命令和菜单事件，不宣称完整原版 API 兼容。
- 外部控制：隐藏 `HwndSource`（标题 `DeskPinsMain`）接收注册消息 `DeskPins.Control`；`lParam=0x44504D31` 为约定值，`wParam` 指定动作：`1` 切换 Manage notes（`ToggleManage()`）、`2` 新建便签（`New()`）、`3` 切换全部便签显隐（`ToggleAll()`）；分别与 `WM_HOTKEY id=3 / 1 / 2` 走同一函数。应用未运行时窗口不存在，调用方忽略。`ApiService` 另有 `toggle-manage` 诊断命令。

## 7. 易踩的坑 / 设计取舍

- 不把历史便签全部创建为窗口，仅为需要显示的便签创建界面。
- 不能把窗口 Closing 一律当成用户关闭便签：Windows 注销 / 关机、强制结束和外部关闭都会让窗口收到 Closing；会话结束必须先置 `SessionEnding`，否则会把有窗口的桌面便签批量移入 Closed（「已关闭」）。用户主动关闭（× / 菜单 / Alt+F4）仍走 CloseNotes。
- 不在 UI 线程播放完整唤醒声音；网络 I/O 异步，保存与短事务在 UI 线程串行执行。
- 托盘不再承载导入 / 备份 / 恢复 / 救回；这些操作只在设置-数据页，避免两套入口行为漂移。BuildTrayMenu 独立构造、不显示图标，供 testMode 回归；菜单只能向 ShortcutFor 查询 DefaultShortcuts 已登记动作，截屏无快捷键不查询，新建提示读取 GlobalNewKey。
- WinForms `ContextMenuStrip` 的 Click 在菜单消息循环内执行；不要在回调里直接 `ShowDialog` / 打开 WPF 模态窗口，否则菜单循环与 WPF 模态循环互锁，点击「从屏幕截取新建…」会表现为整个应用卡住。统一用 `Application.Current.Dispatcher.BeginInvoke` 把动作排到菜单关闭后执行。
- 批量显隐必须覆盖整个 Sync / 窗口关闭过程，而不是只保护显示方向：活动便签关闭会同步激活下一张，ClickMakesVisible 的 Activated → ShowAllNotes 会抵消首次隐藏；ToggleAll / ShowAllNotes 共用 visibilityChanging，不能在 Activated 里另加延时绕过。
- 外部快捷键工具（AutoHotkey）只向隐藏控制窗口投递切换消息，不启动第二进程、不复制开关逻辑；AHK 只在 `WinExist("DeskPinsMain ...")` 成功时发送，应用未运行即忽略。`Native.ActivateWindow` 统一处理最小化恢复与前台，调用方先 `AllowSetForegroundWindow` 可避免前台锁；权限不一致时 UIPI 会拦截窗口消息，需同权限运行。
- 全局隐藏缓存 `NoteWindow` 是用隐藏期间的内存换复显速度；不要把这些窗口放回 `Windows`，否则选择、前置、计数和测试会把隐藏便签当成可见窗口。缓存只覆盖“仅因全局 hidden 而不可见”的窗口，关闭 / 存储 / 单便签 / 附着 / 堆叠导致的不可见仍走原有销毁路径。