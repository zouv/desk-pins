# ARCH 分册 · 管理器与堆叠面板（manager）

> 由 ARCHITECTURE.md §0.5 路由进入；小节号与总览一致（§2 入口 / §3 链路 / §4 契约 / §7 坑）。按函数名定位，改结构即同步。

## 2. 任务 → 入口

| 任务 | 入口 |
|---|---|
| 管理布局与预览 | ManagerWindow.Refresh / DisplaySelected / OpenSelected / RestoreSelected / UpdateSelectionSummary / ConstrainPaneWidths / SavePaneWidths / ResizeOutlinePane / PaneSplitter / SelectCategory / ScrollRailToSelection / QueueThinScrollBars / IconButton |
| 管理编辑 / 菜单 / 状态 | ManagerWindow.SaveEditor / QueueEditorSave / ZoomPreview / FlushPending / EditNoteTitle / BeginInlineTitleEdit / Context / SaveManagerState / RestoreManagerState、NotePropertiesWindow.Show、ManagerWindow.ScheduleDisplay / TextMenu / RunEditorAction / HandleEditorKey、TextContextMenu.Build |
| 管理导航与集合 | ManagerWindow.BuildTree / CreateCollectionItem / BeginInlineCollectionRename / EditCollection / DeleteCollection / MoveCollectionItem / NewNoteIn / DropTo / NodeDrop |
| 管理器日历 | ManagerWindow.BuildCalendar / BuildCalendarView / CalendarDay / FocusCalendarDate / MatchesDate |
| 管理器搜索 | ManagerWindow.BuildFindBar / UpdateSearchSummary / ResetSearch / RefreshSearch / SearchResults / OpenSearchTagFilter、SearchTagWindow |
| 堆叠面板 / 前置 | StackDockWindow 构造 / Refresh / FitBar / Toggle / MoveStack / BuildTab / BringForward、AppHost.Sync / BringStacksForward、Native.RaiseNoActivate、NoteStack.AutoColor、Catalog.Normalize |

## 3. 重点链路

- 管理器按分类、筛选、集合属性与计数快照决定是否重建导航并恢复有效筛选；DropTo 先保存编辑再事务移动，子文件夹 Drop 在验证前标记 Handled，避免冒泡再次移动。
- 全部堆叠合并在一个 StackDockWindow 横条：使用独立暗色浮条（`UiTheme.DarkBar*` / `DarkMenu*`，深灰蓝底 #3A434F、浅色文字，高对比度退回系统色），外层 6px 圆角、只保留左右 1px 描边，页签上下贴边并由 `RectangleGeometry` 裁切圆角；左侧 6px 色块表示面板置顶（同便签 Pin：未置顶透明、悬停浅蓝、置顶 #9CC3E5），单击切换；右侧横向页签一栈一个，普通模式为分组色块 + 名称 + 数量，极简模式（Catalog.StackDockMinimal，右键切换）只留色块 + 数量，展开页签用组色掺暗底（TintHex，非法颜色退回面板底色）+ 半粗名称强化状态。单击页签 Toggle；拖动页签经 DragDrop 按左右半区重排 Catalog.Stacks 并持久化，落到底板空白处移到末尾；页签过多时滚轮横向滚动、不显示滚动条。面板按内容自动定宽 / 定高，右侧 14px 手柄拖动位置，位置 / 置顶 / 极简存 Catalog.StackDockLeft / Top / StackDockTopmost / StackDockMinimal；StackDockWidth 仅为旧配置兼容，不再参与布局。Sync 按 Stacks.Count 创建或关闭面板；BringStacksForward 用 SetWindowPos(NOACTIVATE) 前置，ShowActivated=false 不抢焦点。便签左侧 indicator 只表示置顶（6px 浅蓝 #9CC3E5）；所属堆叠颜色显示在标题栏右侧关闭按钮底色（模板内层 Border 圆角 4，Ui.TextOn 自动对比文字）。
- 管理便签为 88px 图标 + 小字导轨与动态工作区：30px 图标下是居中 11px 说明，英文长标签保留至少 68px 文字宽度，分类 10 使用本地化“搜索结果”；Tag 保存稳定分类 id。桌面排除附着 / 堆叠，附着分类显示全部 Attachment != null（含当前可见项）。Home 每行保留分类文字，合计按唯一便签 Id 去重。卡片日期固定为“修改于 + ModifiedUtc”。Stored / Stacks / Tags 显示大纲 + 卡片列表 + 内容三栏，其余分类显示卡片列表 + 内容两栏，Home 为仪表盘；预览分栏 MinWidth=245，保证最小窗口仍有内容空间。导轨视觉顺序由 CategoryOrder 决定，不要用 SelectedIndex 当分类 id。列表头部第 1 行是分类标题 + 右对齐计数，第 2 行是图标操作组 + 右对齐排序下拉（宽度按最长文案 80–96px）；预览元信息与操作按钮同一行、按钮靠右。大纲列首次访问使用星号 Fill，之后按分类保存的像素宽度恢复；窗口变宽时未拖拽的首次布局与预览分担剩余空间。三条集合分类的大纲选中行使用 Selected 浅色背景。管理器滚动条统一为 6px，Loaded / Refresh / DisplaySelected 后由 QueueThinScrollBars 合并调度 UiTheme.ApplyThinScrollBars，不再用 LayoutUpdated 全树扫描。树 / 列表计数写入快照，避免预览保存时反复清空选择。ScrollRailToSelection 在筛选、搜索栏展开或导轨尺寸变化后把当前分类滚入可见。
- 第一分隔条使用自定义 Thumb + ResizeOutlinePane，只同时调整大纲和列表且保持两者总宽不变，第二分隔条与预览不动；大纲最小 100px、列表最小 260px。第二分隔条仍用 GridSplitter 调整列表与预览。不要换回两个 GridSplitter 的 PreviousAndNext 组合，否则拖动第一条时第二条会跟着移动。
- 集合大纲由 Catalog 列表顺序驱动，三个集合分类都有 Tag="all" 的“全部”节点，选中后清空筛选且禁用属性 / 删除。拖拽排序移动 Folders / Stacks / Tags 列表项；文件夹节点上 / 下 1/4 排序，中间 1/2 改 ParentId，禁止自身 / 后代。DeskPins.Collection 与 DeskPins.Notes 分流；属性走 CollectionEditor，行内改名走 BeginInlineCollectionRename，删除后清筛选并重建树。
- 日历由 ManagerWindow.Calendar 自绘，月份 / 星期按 Ui.CurrentLanguage 本地化，计数和列表共用 MatchesDate。月历固定为紧凑 6 周并直接放入日历宿主，不嵌套 ScrollViewer；CalendarDay 支持方向键、PageUp / PageDown 和 Home，FocusCalendarDate 恢复焦点。
- 搜索由查找栏驱动：SearchResults 先保存预览，再按 SearchContent 选择全文或标题 / Id 匹配，最后应用任一标签与六范围筛选。输入 250 ms 防抖，范围 / 标签变化立即刷新；UpdateSearchSummary 显示有效条件，ResetSearch 清关键词 / 标签并开启六范围与正文，保留 Pin / 折叠状态。
- 管理器 OpenSelected 只查看 / 编辑历史便签，不迁移状态；恢复按钮单独走 RestoreSelected。UpdateSelectionSummary 和 Context 根据选择数量 / 状态启停并标明批量后果。SaveEditor 成功才清 dirty，失败保留修改和重试反馈；ConstrainPaneWidths 随工作区尺寸约束栏宽，再按分类保存。
- 列表选中与正文加载分离：SelectionChanged 只更新摘要 / 记忆选中并调用 ScheduleDisplay，由 Background 调度 DisplaySelected；displayVersion 让连续切换只执行最后一次，避免 SQLite 加载与编辑器重建阻塞列表选中态绘制。显式 OpenSelected / Refresh 仍同步显示。正文编辑器使用与桌面便签相同的 TextContextMenu 与右键选区保留逻辑，键盘格式 / Markdown / 查找快捷键经 HandleEditorKey → RunEditorAction 复用同一套动作。预览头部只拼接非空元信息（无标签时不保留末尾换行），元信息行与操作按钮垂直居中对齐并保留 8px 间距；saveFeedback（正文可编辑 / 图片仅预览 / 保存状态）使用 DockPanel.Dock=Bottom，位于正文编辑器或图片预览下方，使用 11px 紧凑小字与 4px 顶距，previewHost 底边距 8px，不要放在编辑器上方或给空标签拼接空行。
- 管理器的集合与预览操作使用 IconButton：固定 32×30、Segoe MDL2 图标、ToolTip 与 AutomationProperties.Name；列表 / 大纲 / 预览各占一行水平排列。空态 CTA 与搜索按钮保留文字；查找栏的关闭 X 已改为重置搜索图标。排序下拉使用 UiTheme.ComboBoxStyle：平面边框、居中文本、自绘下拉项。

## 4. 接口契约

- Note 的管理器展示字段：ManagerTitle 在 Closed 分类显示 `id <Number> <标题>`（Number 是本地自增序号，旧便签在 Reload 时补号；Number=0 时才退回 ShortId）；完整 GUID 在属性页「标识符」/ Identifier 中，序号在属性页「序号」中；DisplayTags 是 Refresh 时从 Catalog.Tags 解析出的 Tag 列表，仅供 WPF 绑定。DateLabel 固定使用 ModifiedUtc，DateLabelPrefix 由 App 层注入本地化“修改于”，Core 不引用 Ui。WPF 绑定只认属性，不认字段。
- 集合顺序即 Catalog.Folders / Stacks / Tags 的列表顺序；ManagerOrder 等字典仍按稳定分类 id 保存。Folder.ParentId 决定层级，拖动排序时先调整列表顺序再写 ParentId。
- NoteStack：Left / Top / Width / Height / Topmost 仅保留兼容（旧逐堆叠窗口已合并为面板），不再参与运行；面板状态在 Catalog.StackDockLeft / Top / StackDockTopmost / StackDockMinimal，StackDockWidth 仅为旧配置兼容、不再决定布局。横条宽度按页签内容自动计算，窗口最小 40 px；Native.Clamp 只负责把位置夹回工作区，极简模式按实际内容收窄，超出屏幕时横向滚动。颜色默认自动分配：NoteStack.AutoColor 取调色板首个未用色，Catalog.Normalize 把空色或旧默认 #FFFFB4 视为未分配并补色，手动改色不受影响。
- Settings.Search*：SearchDesktop / SearchAttached / SearchStored / SearchSleeping / SearchClosed / SearchRecurring 是搜索范围，SearchContent 控制是否查正文，SearchPinFindBar 让查找栏在其他分类也可见，SearchBarExpanded 记住折叠状态，SearchTagFilter 保存标签 id（任一匹配）。
- ManagerOutlineWidths / ManagerListWidths：按分类索引保存管理器的三栏 / 两栏宽度；Home 不显示列表，Stored / Stacks / Tags 保存大纲和列表宽度，其他分类保存列表宽度。切换分类前 SaveCategoryState 写入当前实际宽度，返回时 ApplyLayout 优先恢复该像素值（无记录才首次 Fill）。
- Settings.ManagerSelectedNoteIds / ManagerFilters：按分类保存选中的便签 Id 列表和 folder / stack / tag 筛选；切换分类、刷新和关闭管理器都保留。ManagerCategory / ManagerFolderFilter / ManagerStackFilter / ManagerTagFilter / ManagerSelectedNoteId / ManagerCalendarDate 继续保存最后活动分类的兼容状态，`RestoreManagerState` 在构造时恢复；失效的 Id 或已删除便签直接忽略。

## 7. 易踩的坑 / 设计取舍

- 堆叠面板 ShowActivated=false，前置用 SetWindowPos(NOACTIVATE)，不能抢走便签焦点；逐堆叠置顶已废弃，置顶是面板级（Catalog.StackDockTopmost），不要让 NoteStack.Topmost 参与运行行为。AppHost.Sync 只在可见性状态真正变化时对 StackDockWindow 调用 Show/Hide，不能每次 Sync 重复 Show；Refresh 用 minimal / 堆叠 id·名称·颜色·计数 生成签名，数据未变时保留现有页签 Border，展开态变化通过 tabVisuals 原地更新；Toggle 先应用页签视觉再由 Dispatcher Background 同步便签窗口，并用 120ms 防抖保存 Catalog，避免展开大堆叠阻塞点击反馈。NoteWindow 文本与图片内容在非 testMode 下推迟到 Background 加载（窗口先显示空壳），避免展开堆叠时同步 SQLite 读盘 + RTF 解析 / 图片解码阻塞 UI 线程。面板是横向暗色圆角标签条：颜色集中在 `UiTheme.DarkBar*` / `DarkMenu*`，不要恢复硬编码白底 / 深字；root Border 只画左右描边（1,0,1,0）并使用 6px 圆角，layout 用 `RectangleGeometry` 裁切，避免置顶色块 / 页签盖住圆角；页签上下不留 Margin，直接贴边表示“外露”。宽度由页签内容决定，不要重新挂 WindowResize 或写 StackDockWidth，移动位置只走右侧手柄。拖动页签排序必须先 Remove 源项再取目标索引，否则源项在目标之前时左半区会插错位置；排序结果就是 Catalog.Stacks 顺序，管理器大纲同源。便签左侧 indicator 与堆叠分组色是两个语义：indicator 只表示置顶，分组色只放在关闭按钮底色与页签色块，不要再混用。
- 管理便签的内容区是独立第三栏（Home 除外），不要恢复旧的“列表占满 + 隐藏预览”结构；BuildTree 必须把计数纳入快照，否则预览保存会清空选择。
- 管理器预览头部的空白不要靠删 Margins 解决：无标签时不要给元信息 TextBlock 拼末尾 `\n`，否则会占出一整行空白；编辑提示应 Dock.Bottom 放在正文下方，而不是塞在元信息和编辑器之间。
- 不要在 notes.SelectionChanged 里直接调用 DisplaySelected：SQLite 加载与整块预览重建会让列表选中态等到加载结束才绘制，表现为点击后卡顿。选中变化走 ScheduleDisplay，用 displayVersion 取消过期任务；关闭管理器时也要递增版本。正文右键菜单不要再在 ManagerWindow 里另拼一套，统一走 TextContextMenu.Build。
- 管理便签的工作区是分类相关布局：不要在所有分类常驻 Stored folders / Stacks / Tags 大纲；只有 2 / 8 / 9 显示大纲，Home 显示仪表盘，其余显示列表 + 内容。第一分隔条必须保持大纲+列表总宽不变（自定义 Thumb），第二分隔条独立调整列表与预览；大纲最小 100px、列表最小 260px。分隔条宽度按分类读取 / 保存 ManagerOutlineWidths / ManagerListWidths，保存时不要覆盖其他分类。
- 管理便签的导轨可重排，但分类 id 必须稳定：CategoryOrder 只决定显示顺序，所有筛选、设置字典、布局判断都用 ListBoxItem.Tag；改成 SelectedIndex 会让已保存的列宽 / 排序错位。
- TreeViewItem 拖拽高亮用本地 Background，清理时用 ClearValue 而不是赋 Transparent，否则会压掉默认选中样式。文件夹 Drop 的 1/4、1/2、1/4 分区分别对应排序前、改父目录、排序后；集合排序不要重建 Catalog 字典。
- WPF 绑定不读公共字段。管理器卡片新增展示字段时用属性（如 ManagerTitle / Identifier / DisplayTags、Tag.DisplayName / ColorHex），字段只用于序列化或内部计算。
- 日历与搜索是同一套筛选的两处呈现：日格计数与日历列表必须共用 MatchesDate；搜索的范围 / 标签 / 正文开关必须同时作用于 SearchResults，不要在 Refresh 的 switch 里另外拼一套条件。月历不要套内部 ScrollViewer：用 26px 日格和 32px 月份栏固定 6 周，最小窗口仍要让便签列表 ≥120px。
- 管理器操作按钮统一用 IconButton（32×30、图标 + ToolTip + 自动化名称），不要恢复尺寸不一的文字按钮组；空态 CTA 与搜索按钮保留文字，查找栏重置/展开使用图标。排序下拉必须使用 UiTheme.ComboBoxStyle（平面边框、居中文本、自绘 Popup 和菜单项），否则会退回系统灰色下拉样式；新增操作时同时检查列表、大纲、预览三行是否各自单行对齐。
- 分类宽度 / 选中 / 筛选在切换前由 SaveCategoryState 写入 Settings，切换后再 RestoreCategoryState / RefreshCore 恢复；只靠关闭时 SaveManagerState 会导致切回分类重置。首次访问无保存宽度才 Fill，之后恢复像素值。
- 管理器的集合大纲使用自定义 TreeViewItem 模板：默认模板的系统选中色会覆盖样式 Background，必须由模板的 Bd 触发器绘制 Selected 浅色背景；展开按钮绑定 IsExpanded，叶子节点隐藏。显式创建的 TreeViewItem 也要赋 Style（只设 ItemContainerStyle 不够），否则子目录会用默认模板导致计数列不对齐；缩进通过每层 Padding 实现，ItemsPresenter 不再加左边距，计数才能统一贴右。不要只改 ItemContainerStyle 的 Background 就宣称选中色已改。