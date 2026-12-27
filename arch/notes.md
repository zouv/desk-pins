# ARCH 分册 · 便签与公共 UI（notes）

> 由 ARCHITECTURE.md §0.5 路由进入；小节号与总览一致（§2 入口 / §3 链路 / §4 契约 / §7 坑）。按函数名定位，改结构即同步。

## 2. 任务 → 入口

| 任务 | 入口 |
|---|---|
| 编辑 / 格式 / 窗口 | NoteWindow.Run / HandleKeyDown / Zoom / TextMenu / Menu / Flush、TextEditor.Format / FontDialog / Scale / Read / Write / Link / InsertLink / EditLink / UpdateLink / RemoveLink / LinkAt、LinkEditorWindow、TextFormatWindow.ApplyChanges、Native.IsCursorOverTitleBar |
| 图片算法 | ImageEditor.BeginStroke / ContinueStroke / CommitStroke / CancelEdit / Transform / Crop / ResizeImage、RasterCanvas |
| 屏幕截取 | AppHost.Capture、CaptureWindow 构造 / Result |
| 关于窗口 | AboutWindow 构造 / VersionText、AppHost.BuildTray 的“关于 DeskPins”菜单项 |
| 公共弹框 / 按钮 / 菜单 / 滚动条 | UiTheme.Apply / ApplyThinScrollBars / QueueThinScrollBars / ButtonStyle / ComboBoxStyle / SwitchTemplate / CheckBoxStyle / TabControlStyle / TabItemStyle、Ui.DialogContent / FitDialog / ActiveWindow / PrimaryButton / DangerButton / Item / StateText、TextContextMenu.Build、NoteWindow.Menu / TextMenu / ImageMenu、NotePropertiesWindow.Show |
| 窗口边缘缩放 | WindowResize.Attach / Calculate、NoteWindow 构造、StackDockWindow 构造 |
| 标题栏聚焦色 / Pin 色块 | NoteWindow 构造（indicator 事件）、ApplyAppearance / UpdatePinIndicator |
| 拖拽吸附 | AppHost.SnapAfterDrag、NoteWindow.DragTitle / MoveSelected |
| 便签层级 / 聚焦顺序 | NoteWindow 构造（Activated）、AppHost.NoteActivated / ShowAllNotes / RaiseInFocusOrder / BringForward、Native.RaiseNoActivate |
| Markdown 编辑 / 粘贴 / 导出 | NoteWindow.TextMenu 的 Markdown 子菜单、MarkdownEditing.TryAutoFormat / CommitInline / Enter / ApplyHeading / ToggleQuote / ApplyBulletList / ApplyTaskList / ApplyInlineCode / ApplyCodeBlock / ConvertSelection / PasteMarkdown / CopyMarkdown、MarkdownList.TryMarker / Apply / NextMarker / ReplaceMarker、MarkdownRenderer.ToFlowDocument / RenderBlocks / RenderInlines / ConvertLists、MarkdownExporter.ToMarkdown、TextEditor.MarkdownAutoFormat |

## 3. 重点链路

- 文本编辑 → QueueSave（600 ms 合并）→ Flush → RTF / plain → NoteLibrary.Save → SQLite。失去焦点与退出也保存；保存失败保持 dirty，阻止依赖保存成功的状态迁移。
- 图片鼠标事件调用 BeginStroke / ContinueStroke / CommitStroke；提交才建立撤销并通知保存，CancelEdit 恢复笔画前图像。选区操作只更新显示，Escape 由 NoteWindow 转发。
- 无边框便签缩放由 WindowResize 监听 Window 的 Preview 鼠标事件，在四边 6px 内手动改 Left / Top / Width / Height；NoteWindow 完成时写回 Note。NoteWindow 通过 Attach 的 blocked(Point) 回调把左侧 6px Pin 色块排除在缩放热区外，否则 Preview 阶段会先显示缩放光标并吃掉色块点击。缩放期间 NoteWindow 抑制多选拖动与组移动，最小尺寸由调用方传入。堆叠面板已改为按页签内容自动定宽 / 定高，不再挂 WindowResize，移动位置用横条右侧手柄。
- 便签标题拖动期间 MoveSelected 只同步组内窗口；DragMove 返回后才由 SnapAfterDrag 按屏幕 / 其他便签边缘吸附，避免连续吸附把小幅拖动拉回原位。SnapAfterDrag 移动全部选中窗口；按住 Alt 反向切换吸附。
- TextEditor 在 FlowDocument.Resources 注入 Paragraph Margin=0 隐式样式，并在 Read / TextChanged 归一化段落边距，避免 Paragraph 自动边距形成多余空行。
- NoteWindow.Zoom 与 ManagerWindow.ZoomPreview 分别统一桌面便签 / 管理器预览的 Ctrl+滚轮缩放：有选区只缩放选区，无选区缩放全文；TextEditor.Scale 按连续文本段读取原字号，ScaledSize 每段固定增减 1px、分别限制范围，保留混合字号的相对大小，逆序应用后恢复选区。Read 在 RTF 加载后把各段字号归一化为整数 px。右上角 Tip 显示 1200ms，统一字号显示整数、混合字号显示整数 px 范围，不抢焦点或鼠标；管理器缩放走 QueueEditorSave 自动保存，图片仍使用原比例范围。
- 新建便签统一经过 NoteLibrary.Create：先用 Styles[0] 应用颜色等其他样式，再以 Settings.DefaultFontName / DefaultFontSize 覆盖字体和字号，因此桌面、API 与管理器入口一致，已有便签不受影响。
- NoteWindow.Menu 顶层：置顶 / 卷起 / 锁定内容 / Solo 并列，Solo 默认快捷键 Ctrl+Shift+Y（AppHost.DefaultShortcuts / ShortcutOrder，设置快捷键页“窗口与外观”分组）；仅显示此便签旧文案已移除。已附着便签显示“修改附着…”与直接“Detach”项（事务清空 Attachment 后 UpdateAttachments），不再要求进入 AttachWindow 才能分离。TextEditor.Link 只询问链接地址，有选区取所选文字、无选区取链接地址作为显示文字。
- TextEditor.FontDialog 打开 TextFormatWindow；无选区目标为全文，有选区只处理选区。对话框以 dirty 标志保证只有显式修改的属性才应用，混合值和第三态复选框保持不变；下划线 / 删除线共用 Inline.TextDecorationsProperty，ApplyDecoration 按文本段保留另一种装饰。NoteWindow 在右键位于现有选区内时拦截 RichTextBox 的右键按下默认行为，避免选区折叠后再生成格式菜单。
- 正文右键菜单由 TextContextMenu.Build 统一生成：桌面便签传入 Run / Host.Paste，管理器预览传入 RunEditorAction / PasteIntoPreview；剪切、格式窗口、链接编辑 / 移除、Markdown、段落、插入、查找与高亮条目只维护这一份，两个入口的菜单不会各自漂移。HyperlinkForContextMenu 优先使用右键按下时记录的 TextPointer，取不到再用光标 / 选区，所以右键点击超链接可定位到对应链接并交给 LinkEditorWindow 编辑或 RemoveLink 拆回普通文本。
- 链接交互与协议策略：TextEditor 在按住 Ctrl 悬停时显示手型光标与目标地址 Tip（普通文本 URL 与 Hyperlink 都通过 LinkAt / LinkPolicy.FindAutoLink 解析），Ctrl+左键调用 OpenLink；普通点击不导航，只把光标放进链接文字便于编辑，Hyperlink.RequestNavigate 也只在 Ctrl 按下时放行。OpenLink 先经 LinkPolicy.IsAllowed 检查内置 http / https / mailto / file 与 Settings.CustomLinkSchemes，再按 Uri.OriginalString 交给 ShellExecute；未在白名单的协议提示到 设置 → 内容 → 链接协议 添加。MarkdownRenderer 仍为任意绝对 Uri 设置 NavigateUri / ToolTip，让目标地址可悬停识别，安全拦截集中在一处点击入口。插入链接 Link() 只询问链接地址：有选区时把所选文字作为显示文字，无选区时用链接地址本身；不再先弹“显示文字”对话框，显示文字由 InsertLink / 右键 EditLink 维护。
- 标签打组：Note.TabGroupId / TabOrder 记录组与页签顺序，Catalog.TabGroupActive 记住每组活动页签；AppHost.TabGroupMembers 按 TabOrder 排序，主便签 = 第一个页签，SyncGroupStack 把主便签 StackId 同步到组内全部成员（创建、插入、重排、移出后都重新计算），所以 Stack / 管理器分类与堆叠面板计数自动跟随主便签。AppHost.Sync 对同组非活动便签保留在 hiddenWindows 缓存，只显示活动页签窗口；切换由 ActivateGroupTab 复制当前窗口几何、更新活动页签并复用缓存窗口。NoteWindow.UpdateTabBar 在标题栏内显示页签条并隐藏标题文字（Rolled 时同样保留页签组），选中页签取标题栏背景色提亮后的同色系背景与 Ui.TextOn 对比前景，未选中页签使用同色系变暗背景 + 1px 亮边框、悬停微亮，不按便签颜色着色；页签标题 MaxWidth=84、单便签标题 MaxWidth=120 且左对齐，避免铺满标题栏；根 Grid 行顺序仍为标题 / 内容。拖拽页签经 WPF DragDrop + DeskPins.NoteTab（reorder / MoveTabRelativeTo / MoveTabToGroupEnd / DetachGroupTab），拖到任意便签窗口合并，拖出窗口分离，页签右键可移出分组；tab/tabBar/窗口 DragOver 通过 titleDropIndicator 在父子页签边界显示竖向落位线。拖动便签标题栏改为自有鼠标捕获实现（不再调用阻塞消息循环的 DragMove），移动时由 AppHost.UpdateTitleDragIndicator 检查光标是否落在另一便签标题栏并显示落位线，松手时 TryMergeDraggedWindow 按目标组 DropSlot 插入并调用 MergeNoteInto；合并到已有分组时保留目标组当前活动页签与窗口几何，独立目标以 B 为活动页签。删除 / 关闭 / 休眠便签由 NoteLibrary 清空 TabGroupId，剩余单页签自动解散分组。任何使分组活动页签改变的入口（合并 / 搬出 / 移出 / 解散）都要先 CaptureGroupGeometry，再交给 NormalizeGroup 把原组窗口的 Left / Top / Width / Height / Rolled 复制给新活动页签或剩余单页签，避免组窗口跳回该页签入组前的旧尺寸位置。
- 便签窗口透明度恒为 Note.Opacity（右键菜单 / 样式 / API 显式设置），不随焦点变化；聚焦只靠标题栏底色区分（活动 #4A4A4A / 非活动 #6B6B6B，定义在 UiTheme.TitleActiveColor / TitleInactiveColor，皮肤窗口沿用皮肤标题色）。标题栏左侧 6px Pin 色块同时是置顶开关：未置顶时悬停预览浅蓝、单击置顶，已置顶时保持 #9CC3E5、再单击取消；色块在 MouseLeftButtonDown 中标记 Handled，避免触发标题拖动 / 双击行为。Secret 便签失焦仍隐藏内容，属隐私行为不受此影响。
- Solo 模式由 AppHost.solo / SoloId、Solo(Note) 与 Sync 的 NoteEligible 控制：右键顶层“Solo”与默认快捷键 Ctrl+Shift+Y 切换，Sync 只保留 Solo 便签窗口，关闭 / 休眠 / 移出桌面的 Solo 便签自动清除 solo 并恢复其他便签（同步隐藏 StackDockWindow）。NoteWindow.ApplyAppearance 依据 Host.SoloId == Note.Id 显示标题栏 SOLO 徽标（UiTheme.SoloColor #2F8F83），并把边框切为 2px 强调色；优先级为闹钟闪烁 > Solo 边框 > 多选蓝色 > 默认 / 皮肤，左侧 Pin 色块仍只表示置顶，高对比度使用系统 Highlight / HighlightText。
- 点击穿透由 NoteWindow.ApplyGhostState / UpdateGhostHitTest / SetGhostStyle 驱动：不设置整窗 WS_EX_TRANSPARENT，而是用 30ms DispatcherTimer 加窗口 MouseLeave / PreviewMouseMove，根据 Native.IsCursorOverTitleBar 判断光标是否在标题栏 22px 区域，动态切换 Native.SetGhost 的 WS_EX_TRANSPARENT；正文区域透传到下层窗口，标题栏保持可拖动和右键菜单，因此可右键标题栏 → 显示与行为 → 点击穿透取消。Native.SetGhost 只在样式实际变化时改写并调用 SetWindowPos(SWP_FRAMECHANGED) 刷新命中测试，NoteWindow 用 ghostTransparent 缓存避免 30ms 轮询反复改写样式导致点击被吞；关闭窗口时停表并清除样式。
- 便签层级按聚焦顺序：NoteWindow.Activated → AppHost.NoteActivated 把便签 Id 移到 focusOrder 末尾，并 RaiseNoActivate 前置；ClickMakesVisible 打开时 ShowAllNotes 仍显示全部便签，但必须按 focusOrder 逐张前置、把触发显示的便签约在最后，不能再按 Windows 字典顺序批量前置，否则后遍历的便签会盖住刚点击的便签。置顶（Topmost）仍由系统分层保证，未置顶便签不会盖住置顶便签；托盘“前置所有便签”也按 focusOrder 激活最近聚焦的便签。
- 公共弹框：Ui.DialogContent 提供滚动正文与固定按钮页脚，FitDialog 限工作区并为非任务栏窗口补活动 Owner；PrimaryButton / DangerButton 区分主要 / 危险动作，确认默认 No。输入框在 Loaded 后 Dispatcher 聚焦 / 全选；集合、提醒、附着验证失败定位字段，危险动作独立并明确后果。ScheduleWindow 仅对已有休眠 / 重复或闹钟显示“现有提醒”清除区。
- 菜单按需生成：Ui.Item 接收 check / enabled；NoteWindow.Menu 首层保留常用操作，将整理、显示行为、导出传输分别收进二级菜单并保留快捷键，仍标明关闭可恢复、永久删除及传输后关闭；Alt+F4 只关闭当前便签（进入 Closed），不退出应用。TextMenu 按选区动态显示所选文字 / 全文格式，段落、插入和高亮分组，按锁定、选择、剪贴板状态启停；ImageMenu 按锁定、选择、剪贴板和 CanUndo / CanRedo 启停。BuildTray 分新建（常用「新建便签」+「新建」子菜单）、显隐 / 管理、发送 / 工具与退出组；悬停提示说明截屏用途；数据维护只在设置页。
- 便签属性由 NotePropertiesWindow 统一提供：NoteWindow.Menu 的“属性…”与管理器预览 / 右键入口都调用它，只读展示标题、状态、类型、时间、文件夹、堆叠、标签、加密 / 锁定、本地自增序号与完整 GUID 标识符；不要再在各自窗口重复拼一套属性弹框。
- Markdown 列表不使用 WPF List，而是带行首标记的普通段落（MarkdownList）：`•` / `1.` / `☐` / `☑` + 空格，`Padding.Left` 与负 `TextIndent` 形成悬挂缩进，负首行缩进只抵消标记宽度、保留层级位移，上下 Margin 固定 1px，嵌套层级用零宽空格前缀写入 RTF（PlainText / 导出时剔除）。回车在非空列表项后新建同类型项（编号递增、任务默认 ☐），空列表项回车退出；Tab / Shift+Tab 按约四个空格调整层级，Enter 保持当前层级，有序项按目标层级的同级前项续号、没有同级前项则从 1 开始。Tab 在 TextEditor 所属窗口的 PreviewKeyDown 中处理（RichTextBox 类处理可能吞掉 Tab），旧 WPF 列表按 Tab 时自动迁移；旧便签的 WPF List 在 TextEditor.Read 中由 MarkdownRenderer.ConvertLists 迁移。任务勾选框统一使用 Segoe UI Symbol 字体的 `☐` / `☑`，由 TextEditor 的 PreviewMouseMove / PreviewMouseLeftButtonDown 提供手型光标与单击切换，命中区向右侧扩展。
- 列表菜单切换类型时同时清理旧层级前缀；ReplaceMarker 必须支持零宽前缀、标记和空格分属不同 Run 的段落，不能只改 FirstInline。
- Markdown 自动识别在空格触发：`[ ]` / `[]` / `[x]`（含全角括号与全角空格、行首少量空格）任务、`|` / `>` 引用、`` `内容` `` 行内代码、成对围栏代码块、列表 / 标题；有序列表保留用户输入的起始数字，不强制改成 1。段落回车：引用与代码块直接退出到正文段落（Shift+Enter 在块内换行）；标题段后新建普通段落；任务 / 列表按上述规则续项。
- 手写空格缩进的列表（`    •` / `    1.` / `    ☐` / `    -` / `    [ ]`）由 TryRawList 处理：回车按相同前导空格续写下一项（编号递增、任务默认 ☐），空项回车退出；Tab / Shift+Tab 直接增删四个前导空格，不用 MarkdownList 的层级前缀。正文 / 引用 / 代码块内 Tab 也插入四个空格，Shift+Tab 删除最多四个前导空格。
- TextEditor 必须开启 IsInactiveSelectionHighlightEnabled：右键菜单 / 其他窗口获得焦点时，选中文字仍要显示选区高亮；右键点击选区内由 PreviewMouseRightButtonDown 拦截默认折叠，不能再依赖焦点保持。
- 标题字号 = 文档基础字号 × 级别系数（MarkdownRenderer.HeadingSize）；导出只识别 H1–H5，H6 与正文粗体同字号，按粗体段落导出。`.md` 导出走 AppHost.ExportTo，用 TextEditor.Read 后 MarkdownExporter.ToMarkdown，不把导出结果反写回 Note.Body；嵌套列表统一每级四格，兼容有序列表至少三格的子级缩进要求。

## 4. 接口契约

- Note 的卷起独立位置使用 ExpandedLeft / ExpandedTop / RolledLeft / RolledTop 可空字段；只有 Settings.RolledDifferentPosition 打开时才读写。
- TextEditor.PlainText / SelectedPlainText 从当前文档读取；在保存合并延迟内，复制、自动宽度和替换判定不能依赖 Note.PlainText 缓存。ShortcutFor 同时供菜单和键盘分发读取。
- 链接协议白名单：Settings.CustomLinkSchemes 保存规范化（小写、去 :// 后缀、去重）后的自定义协议；LinkPolicy.BuiltInSchemes = http / https / mailto / file 始终允许，链接地址编辑只校验绝对 Uri，是否允许打开在 Ctrl+点击时按当前设置判定。TextEditor.CustomLinkSchemes 由 NoteWindow.ApplyAppearance / ManagerWindow.DisplaySelected 同步，设置保存后 ApplySettingsReport 还会调用 ManagerWindow.RefreshEditorSettings。
- UiTheme.Apply 设置目标窗口 Resources，并在 Loaded 后统一实际 ScrollBar 尺寸；动态内容用 QueueThinScrollBars 合并调度。Ui.DialogContent 的按钮不随正文滚动。UiTheme.ComboBoxStyle(centered) 提供平面边框、可选居中文本、Accent 焦点 / 悬停和自绘 Popup/ComboBoxItem，供管理器排序（居中）与设置下拉（左对齐）共用；SwitchTemplate / CheckBoxStyle / TabControlStyle / TabItemStyle 为设置界面提供统一开关、复选框与分段页签，颜色全部取 UiTheme token（Accent / Surface / Background / Text / Muted / Border / Hover / Selected / SelectedText / TrackOff / TrackHover / Danger / DangerBackground）并保留高对比度回退。Ui.Item 的 check=null 表示非勾选菜单，enabled 决定可用性；ImageEditor.CanUndo / CanRedo 同时检查 Locked 与各自历史栈。WindowResize.Attach 的 blocked(Point) 返回 true 时不启动缩放，并清除缩放悬停光标，用于让与边框热区重叠的交互控件优先。

## 7. 易踩的坑 / 设计取舍

- 便签 / 堆叠使用 WindowStyle=None + ResizeMode.NoResize，没有原生非客户区缩放；不要再通过 WM_NCLBUTTONDOWN 模拟，改用 WindowResize 的应用内命中与拖拽。
- WindowResize 在 Window 的 Preview 阶段处理边框，优先级高于子元素；任何落在 6px 边框热区内的交互控件（如便签左侧 Pin 色块）都必须通过 blocked(Point) 排除，否则会先出现缩放光标、点击被子元素收不到。
- 自动吸附只在 DragMove 返回后执行；不要在 MouseMove 中实时吸附加回窗口，否则小幅拖动会看起来“拖不动”。
- Paragraph 的 Margin 可能是 Auto 或由 RTF 显式带入；TextEditor 必须用隐式样式和归一化保持 0，否则会出现多余空行。
- RichTextBox 右键按下可能折叠现有选区；若点击位置在选区内，NoteWindow 必须先保留选区再打开 TextMenu，否则“设置所选文字格式”会错误退化为全文格式。TextFormatWindow 不要直接覆盖整个 TextDecorationsProperty，否则设置下划线会清除删除线，反之亦然。
- WPF 字号在此功能中直接按 px 使用，不再做 pt × 4/3 换算；RTF 的半磅量化会在读回时产生 .333 / .667 等小数字号，只在 Tip 格式化不够，Read 后必须按文本段取整。
- UiTheme 只覆盖工具窗口，便签正文保留用户色彩，堆叠面板用中性底 + 分组色块；不要向 Application 注入隐式输入样式。FitDialog 对非任务栏窗口补 Owner，设置窗口必须保持 ShowInTaskbar=true / 无 Owner；按钮 / 菜单的启停与明确文案不能代替处理函数的安全检查。
- 自定义便签背景的前景色由 Ui.TextOn 按 WCAG 相对亮度分别比较黑 / 白对比度，不能用简单亮度阈值；标题栏固定配色也要分别验证活动 / 失焦背景上的文字对比度。
- ScrollViewer 默认模板会给 ScrollBar 写入系统 17px 宽度，单靠隐式 Style 的 Width setter 不生效；UiTheme.ApplyThinScrollBars 把实际 ScrollBar 的 Width / Height 设为 UiTheme.ThinScrollBarSize（当前 6px），由 UiTheme.Apply 在窗口 Loaded 接入，NoteWindow 创建编辑器和 SettingsWindow 切页后补充调度，ManagerWindow.QueueThinScrollBars 在 Loaded / Refresh / DisplaySelected 后合并调度。不要把“细滚动条”只做成 UiTheme 样式而不验证可见 ScrollBar 的 ActualWidth / ActualHeight。
- 便签窗口必须同时设置 `WindowStyle=None` 与 `AllowsTransparency=true`，`Window.Opacity` 才会通过 WPF 分层窗口生效；不要再通过 `SetLayeredWindowAttributes` 手动改非透明窗口的 alpha（WPF 会重置 `WS_EX_LAYERED`）。`Native.SetGhost` 只负责 `WS_EX_TRANSPARENT`。
- 便签透明度不参与焦点状态：OpaqueEditing / RestoreOpacityAfterEditing（编辑强制不透明 + 失焦淡出）已按用户要求移除，聚焦只靠标题栏高亮区分，不要再引入随焦点变化的透明度或动画。
- 不要在 Activated / ShowAllNotes 中按 Windows.Values（字典顺序，与聚焦无关）批量 RaiseNoActivate：最后遍历到的便签会盖住用户刚点击的便签。层级只认 AppHost.focusOrder，聚焦变化走 NoteActivated；focusOrder 是会话内顺序、不持久化，重启后按便签恢复创建顺序。
- 链接点击必须与编辑分离：普通点击超链接不能被 Hyperlink 默认导航抢走，否则链接文字无法直接编辑；统一用 PreviewMouseLeftButtonDown 拦截 Ctrl+点击并在 RequestNavigate 中也检查 Ctrl，普通点击手动放光标。OpenLink 必须使用 uri.OriginalString 而不是 AbsoluteUri，后者会为自定义协议插入 `/` 改写 host / path（如 `scheme://open?` 变成 `scheme://open/?`）。纯文本自动链接正则不能只写 https? / mailto / file，需覆盖 `[A-Za-z][A-Za-z0-9+.-]*://`。
- 点击穿透不要改用 WM_NCHITTEST 返回 HTTRANSPARENT：该返回码只对同线程窗口生效，无法把鼠标透传给其他进程；整窗设置 WS_EX_TRANSPARENT 又会让标题栏一起穿透、无法再取消。维持 NoteWindow 按光标是否位于标题栏动态切换 WS_EX_TRANSPARENT 的方案，改穿透区域时必须同时保留标题栏交互与关闭清理。
- 标签组修改必须通过 AppHost 的 CreateTabGroup / AddNoteToGroup / MoveTabRelativeTo / MoveTabToGroupEnd / DetachGroupTab / SetNoteStack 走统一重排与 SyncGroupStack；不要直接改单个成员的 TabGroupId / TabOrder 或只改主便签 StackId，否则页签顺序、活动页签或堆叠归属会漂移。活动页签变化时还要把原组窗口几何传给新活动页签（CaptureGroupGeometry → NormalizeGroup），否则缓存窗口会按旧 Note 几何 ApplyModel，表现为合并 / 移出后原分组窗口尺寸与位置被重置。隐藏的非活动页签窗口属于组缓存而非全局隐藏缓存，Sync 需同时清理不存在的便签。
- 内容懒加载（NoteWindow.contentLoaded）在 Background 加载完成前编辑器内容为空；Flush 必须检查 contentLoaded，未完成时只能更新窗口几何并通过 NoteLibrary.Save 只写 metadata（Note.Body 保持 null 时 Repository.Save 只 UPDATE metadata），绝不能 TextEditor.Write / ImageEditor.Bytes 回写空内容，否则失焦 / 关闭 / 多窗口切换时的 Flush 会把原正文覆盖成空 RTF。
- WPF 默认子菜单 Popup 的 HorizontalOffset 为 -2（右侧展开时轻微压住父菜单）；翻转到左侧时同一偏移会在父子菜单间留下缝隙，鼠标跨过缝隙容易触发关闭。所有子菜单统一通过 Ui.Sub 创建，并在 SubmenuOpened 时把 PART_Popup.HorizontalOffset 归零，左右展开都与父菜单贴齐；不要绕开 Ui.Sub 另建带子菜单的 MenuItem。
- Markdown 转换只在输入边界（空格 / 回车 / 粘贴）执行，不要在 TextChanged 里全量解析，否则会打断光标、输入法和撤销栈。段落已有手工格式或超链接时 CommitInline 必须跳过，避免重建 Inlines 丢失格式。
- NormalizeParagraphMargins 仍会把段落 Margin 归零；标题 / 引用不要依赖 Margin 做间距（引用用 Padding / Border，标题用字号 / 粗体）。标题字号由基础字号推导，导出必须传入与创建时一致的基础字号，否则 H1–H5 识别会错位；新增 Markdown 语法要同时补 RTF 往返测试。
- Markdown 解析使用 Markdig（BSD-2-Clause，用户批准的第三方依赖），只取 AST，WPF 渲染自写；不要引入 Markdig.Wpf / HTML 渲染器。构建需要 NuGet 还原，发布包必须带上 Markdig.dll 与 System.Buffers / System.Memory / System.Numerics.Vectors / System.Runtime.CompilerServices.Unsafe，`scripts/build.ps1`、`scripts/package.ps1` 的复制清单要保持同步。
- 右键菜单弹出会夺走键盘焦点，WPF 默认隐藏非活动选区；TextEditor 必须保持 IsInactiveSelectionHighlightEnabled=true，并继续在 PreviewMouseRightButtonDown 中拦截选区内右键的默认折叠，否则会出现“选中文字后右键，选区渲染消失”。
- 不要给 WPF List 设置 `List.Padding = 0`：在已加载窗口中会把列表标记挤出布局并让正文贴左（离屏测量看不出来）；Markdown 列表已改用普通段落，WPF List 只保留给旧数据迁移。
- `TextEditor.NormalizeParagraphMargins` 会在 TextChanged 中改格式，必须用 `normalizing` / `loading` 防止递归和 RTF 加载中途枚举到半成品 List；`MarkdownList` 的层级用零宽空格前缀写入 RTF，读写、PlainText、导出必须一致剔除，否则搜索或复制会出现隐藏字符。
- 切换文字方向（设置 → 内容 → Shift+Ctrl 方向，默认关闭）：不要用 `TextRange.ApplyPropertyValue(FlowDirectionProperty)` 切换整篇，它不更新 `Document.FlowDirection` 且会在行内留下本地方向，导致第二次只切光标行；`TextEditor.ToggleDirection` 整篇时设 `Document.FlowDirection` 并清除段落 / 行内本地方向，有选区时只改选区覆盖的段落。快捷键在 `NoteWindow.HandleKeyDown / HandleKeyUp` 用独立的 Shift / Ctrl 按住标记，两个修饰键都松开后才切换一次，`Deactivated` 重置，避免重复触发。
- 引用应用到列表段落时必须把 `TextIndent` 归零，且 TextEditor.NormalizeBlock 检测到引用样式（左边框 / 斜体）时不能再按 MarkdownList 重套负缩进，否则首行会从面板左侧被裁掉；这是 Quote 排版偶发错乱的根因。
- 行内代码转换后必须单独插入一个使用正文字体 / 字号的空格 Run，否则后续输入会继承 Consolas / 代码底色；任务勾选框 Run 要与后面的文字分开，NormalizeCheckboxes 会把 “☐ 正文” 拆成符号字体勾选框 + 正文字体内容，不能再把整个 Run 改成符号字体。
- WPF RichTextBox 的 Tab 可能被键盘导航 / 类处理吞掉，只在编辑器 PreviewKeyDown 处理会表现为“按 Tab 没反应”；TextEditor 必须在 Loaded 时挂到所属 Window 的 PreviewKeyDown，并在 Unloaded 时解挂。旧 WPF List 的 IncreaseIndentation 只改段落缩进、不改列表层级，Tab 时先调用 ConvertLegacyLists 再按 MarkdownList 处理。
- MarkdownList 的 Padding.Left 包含标记宽度与层级宽度，TextIndent 若也按总宽度取负会把 Tab 层级位移抵消，只能抵消基础标记宽度。ReplaceMarker 修改 Run.Text 可能让空 Run 脱离 Inlines，跨 Run 修改必须基于快照遍历。