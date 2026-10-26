# FloatTodo 全面交互设计与性能优化实施方案

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 针对 FloatTodo 的性能开销（后台 80ms 轮询、击键全量刷新）、交互缺陷（右键菜单被自动隐藏打断、光标强行跳尾、关闭按钮行为心智）及视觉体验（浮动面板边界质感、废弃代码）进行全方位优化与修复。

**Architecture:** 
1. 状态驱动的定时器调度：使 `DockController` 的 80ms 轮询仅在窗口展开且贴边状态下激活；
2. 事件细粒度解耦：在 `MemoViewModel` 中分离正文内容变更与结构状态变更，输入时不刷新集合与倒计时；
3. 交互生命周期闭环：右键菜单打开期间通知 `IsDialogOpen` 挂起自动收起；
4. 视觉层级与功能增强：应用 Windows 11 Fluent 浮动表面轮廓、卡片右键快速复制文字、安全清理遗留废弃代码。

**Tech Stack:** WinUI 3, Windows App SDK 2.5.1, .NET 10, Microsoft.UI.Composition, C# 13

---

## 任务拆分与实施清单

### Task 1: 优化 DockController 轮询定时器（按需启停，消除无谓后台能耗）

**Files:**
- Modify: `src/FloatTodo.WinUI/Windowing/DockController.cs`

- [x] **Step 1: 修改 `DockController.cs` 中的 `_poll` 启停逻辑**
- [x] **Step 2: 验证编译与现有自动化测试**
  Run: `dotnet test tests/FloatTodo.Core.Tests/FloatTodo.Core.Tests.csproj`
  Expected: PASS

---

### Task 2: 解耦 MemoViewModel 正文编辑与集合重排（消除打字 CPU 抖动与 GC 压力）

**Files:**
- Modify: `src/FloatTodo.ViewModels/MemoViewModel.cs`
- Modify: `src/FloatTodo.ViewModels/TodayViewModel.cs`
- Modify: `src/FloatTodo.WinUI/Services/TaskReminderCoordinator.cs`
- Test: `tests/FloatTodo.Core.Tests/MemoViewModelTests.cs`

- [x] **Step 1: 在 `tests/FloatTodo.Core.Tests/MemoViewModelTests.cs` 增加验证正文编辑不影响集合顺序与过滤的测试**
- [x] **Step 2: 修改 `MemoViewModel.cs` 与 `TodayViewModel.cs`，实现细粒度变更通知**
- [x] **Step 3: 运行单测验证**
  Run: `dotnet test tests/FloatTodo.Core.Tests/FloatTodo.Core.Tests.csproj`
  Expected: PASS

---

### Task 3: 修复卡片右键菜单弹出时触发自动收起的缺陷（ContextFlyout Glitch）

**Files:**
- Modify: `src/FloatTodo.WinUI/Views/MemoCard.xaml.cs`
- Modify: `src/FloatTodo.WinUI/Views/MemoCard.xaml`

- [x] **Step 1: 修改 `MemoCard.xaml` 和 `MemoCard.xaml.cs`，接入 `IsDialogOpen` 生命周期控制**
- [x] **Step 2: 验证编译通过**

---

### Task 4: 标题栏右上角关闭按钮心智调整与优化（收起/隐藏面板）

**Files:**
- Modify: `src/FloatTodo.WinUI/MainWindow.cs`
- Modify: `src/FloatTodo.WinUI/Views/SettingsPage.xaml` & `SettingsPage.xaml.cs`
- Modify: `src/FloatTodo.WinUI/Strings/zh-CN/Resources.resw`
- Modify: `src/FloatTodo.WinUI/Strings/en-US/Resources.resw`

- [x] **Step 1: 更新资源字典 `Resources.resw` 中的 ToolTip 键值并补充设置页退出入口**
- [x] **Step 2: 修改 `MainWindow.cs` 中的 `hide.Click` 事件实现收起面板逻辑**
- [x] **Step 3: 验证编译通过**

---

### Task 5: 优化卡片点击进入编辑态的光标定位（避免强行跳至末尾）

**Files:**
- Modify: `src/FloatTodo.WinUI/Views/MemoCard.xaml.cs`

- [x] **Step 1: 修改 `MemoCard.xaml.cs` 中的光标设置逻辑**
- [x] **Step 2: 验证编译通过**

---

### Task 6: 为主面板提升 Windows 11 Fluent 浮动表面轮廓质感

**Files:**
- Modify: `src/FloatTodo.WinUI/App.xaml`

- [x] **Step 1: 应用 Windows 11 Fluent `SurfaceStrokeColorFlyoutBrush`，强化边缘与壁纸对比度**
- [x] **Step 2: 验证编译通过与主题适配**

---

### Task 7: 细节增强与遗留废弃代码清理

**Files:**
- Modify: `src/FloatTodo.WinUI/Views/MemoCard.xaml` & `.xaml.cs` (卡片右键菜单增加“复制文字”)
- Modify: `src/FloatTodo.WinUI/App.xaml` (移除未使用的 `CompletedOpacityConverter` 声明)
- Delete: `src/FloatTodo.WinUI/Views/CompletedOpacityConverter.cs`
- Delete: `src/FloatTodo.WinUI/Views/ChecklistNavigation.cs`
- Delete: `tests/FloatTodo.Core.Tests/ChecklistNavigationTests.cs`
- Modify: `tests/FloatTodo.Core.Tests/FloatTodo.Core.Tests.csproj`

- [x] **Step 1: 在右键菜单添加“复制正文”并接入剪贴板 `DataPackage`**
- [x] **Step 2: 安全移除无引用的遗留类并同步工程文件**
- [x] **Step 3: 运行完整自动化测试**
  Run: `dotnet test tests/FloatTodo.Core.Tests/FloatTodo.Core.Tests.csproj`
  Expected: PASS
