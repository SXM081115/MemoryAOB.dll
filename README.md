# MemoryAOB

MemoryAOB 是一个 .NET 8.0 类库，提供游戏内存修改的核心 AOB（Array of Bytes）功能：**特征码扫描**、**代码注入** 和 **内存恢复**。

## 依赖

- **Memory.dll** — 外部非托管包装库，提供 `OpenProcess`、`AoBScan`、`WriteMemory` 等底层内存操作。需放置在项目可解析的路径并通过 `<Reference>` 引用。

## 项目结构

```
MemoryAOB/
  Models/
    AOBInfo.cs        # AOB 特征码定义
    AOBTask.cs        # 运行时注入任务
  Engine/
    AOBScanner.cs     # 异步 AOB 扫描器
    AOBInjector.cs    # 代码注入 / 恢复引擎
  Services/
    MemManager.cs     # Memory.dll 单例封装
  Utilities/
    MemHelper.cs      # JMP rel32 计算、字节格式化、分配/释放枚举
    MemoryUtils.cs    # 空闲内存区域扫描
  Interop/
    Wapi.cs           # Win32 API P/Invoke 封装
```

## 核心概念

### AOBInfo — 特征码定义

每个修改项用一个 `AOBInfo` 描述：

| 属性 | 说明 |
|------|------|
| `Name` | 功能名称（如 "无限弹药"） |
| `type` | 分类标签（如 "战斗"、"金钱"） |
| `AOBCode` | 要搜索的特征码，空格分隔的十六进制字节，如 `"89 87 5C 01 00 00"` |
| `AOBCodeLineByteCount` | 原始指令占用的字节数，用于计算返回地址 |
| `InjectCode` | 注入到 code cave 的自定义汇编字节（可为空表示仅 NOP） |
| `FixCode` | 覆盖原始指令的修补字节（如 `"90"` = NOP，`"66 90"` = 双字节 NOP） |
| `ReCode` | **用户配置的原始字节码保底值**（不含通配符）。自动读取失败时作为最后兜底 |

```csharp
var pattern = new AOBInfo
{
    Name = "无限弹药",
    type = "战斗",
    AOBCode = "89 87 5C 01 00 00",
    AOBCodeLineByteCount = 6,
    InjectCode = "C7 87 5C 01 00 00 E7 03 00 00",  // mov [rdi+0x15C], 999
    FixCode = "90",                                  // NOP
    ReCode = ""                                      // 留空让自动读取填充；也可手动填写保底值
};
```

### AOBTask — 运行时任务

扫描成功后产生，跟踪注入状态：

| 属性 | 说明 |
|------|------|
| `AobInfo` | 关联的特征码定义 |
| `AOBAdress` | 扫描解析出的目标地址 |
| `InjectCode` | 要注入的代码（从 AOBInfo 复制） |
| `FreeAddress` | 分配的空闲内存地址（code cave） |
| `isActive` | 当前是否已激活 |
| `ReCode` | 扫描时自动读取的原始字节码，恢复时优先使用 |

## 用法

### 1. 扫描特征码

```csharp
using MemoryAOB.Engine;
using MemoryAOB.Models;

var scanner = new AOBScanner();

// 可选：订阅进度事件
scanner.ProgressChanged += (_, e) =>
{
    if (e.Success)
        Console.WriteLine($"{e.Pattern.Name} → 0x{e.FoundAddress:X}");
    else
        Console.WriteLine($"{e.Pattern.Name} 未找到");
};

// 异步扫描
var tasks = await scanner.ScanAsync("Game.exe", patterns);
```

`ScanAsync` 内部会调用 `MemMannager.Instance.M.OpenProcess(processName)`，然后逐条调用 `AoBScan` 搜索特征码，返回成功匹配的 `AOBTask` 列表。

扫描成功后会**自动读取目标地址的原始字节**存入 `AOBTask.ReCode`，供恢复时使用。读取字节数为 `5 (JMP) + FixCode字节数`。

### 2. 注入代码

```csharp
var injector = new AOBInjector();

// 订阅通知事件（可选）
injector.StatusChanged += (_, msg) => Console.WriteLine(msg);
injector.ErrorOccurred += (_, msg) => Console.Error.WriteLine(msg);

// 应用注入
bool ok = injector.ApplyTask(task);
```

`ApplyTask` 执行流程：
1. `SuspendThread` 暂停目标进程
2. `MemoryUtils.FindFreeBlockForRegion` 在目标地址附近寻找空闲内存
3. `VirtualAllocEx` 分配可执行内存
4. `MemHelper.CalculateJmpRel32` 计算跳转偏移
5. 在 AOB 地址写入 `JMP → code cave` + `FixCode`
6. 在 code cave 写入 `InjectCode` + `JMP → 返回地址`
7. `ResumeThread` 恢复目标进程

### 3. 恢复 / 清理

```csharp
// 恢复单个
injector.RecoverTask(task);

// 批量恢复所有（应用退出时调用）
injector.RecoverAll(tasks);

// 仅释放内存（不恢复原始代码）
injector.ReleaseAddress(task);
injector.ReleaseAll(tasks);
```

`RecoverTask` / `RecoverAll` 采用**两层回退机制**写回原始字节：

1. **优先** — `AOBTask.ReCode`（扫描时自动从目标地址读取的原始字节）
2. **保底** — `AOBInfo.ReCode`（用户手动配置的原始字节码）

> 注意：旧版直接使用 `AOBCode` 写入恢复，但 `AOBCode` 可能包含 `??` 通配符导致写入失败。新版自动读取机制解决了此问题。

### 4. 完整示例

```csharp
using MemoryAOB.Engine;
using MemoryAOB.Models;

// 定义特征码
var patterns = new List<AOBInfo>
{
    new()
    {
        Name = "金币不减",
        type = "金钱",
        AOBCode = "29 81 24 01 00 00",
        AOBCodeLineByteCount = 6,
        InjectCode = "",
        FixCode = "90",
        ReCode = ""   // 留空，让扫描时自动读取；也可手动指定保底值
    }
};

// 扫描
var scanner = new AOBScanner();
var tasks = await scanner.ScanAsync("MyGame.exe", patterns);

if (tasks.Count == 0)
{
    Console.WriteLine("未找到任何特征码");
    return;
}

// 注入
var injector = new AOBInjector();
injector.ErrorOccurred += (_, msg) => ShowError(msg);

foreach (var task in tasks)
    injector.ApplyTask(task);

// ... 用户使用修改功能 ...

// 应用退出时恢复
injector.RecoverAll(tasks);
```

### 在 WPF / WinForms 中集成

库通过事件与 UI 层解耦，不依赖任何 UI 框架：

```csharp
// WPF 示例
var injector = new AOBInjector();
injector.StatusChanged += (_, msg) =>
    Dispatcher.Invoke(() => StatusText.Text = msg);
injector.ErrorOccurred += (_, msg) =>
    Dispatcher.Invoke(() => MessageBox.Show(msg, "错误"));
```

## MemMannager 单例

`MemoryAOB.Services.MemMannager` 是对 `Memory.dll` 中 `Mem` 类的 double-check locking 单例封装：

```csharp
// 获取 Mem 实例（首次访问时创建）
var mem = MemMannager.Instance.M;

// 直接底层操作
mem.OpenProcess("Game.exe");
var results = await mem.AoBScan("89 87 5C 01 00 00");
mem.WriteMemory("7FFA1B2C0000", "bytes", "90 90 90");
```

## 工具类

### MemHelper

```csharp
// 格式化原始十六进制字符串
MemHelper.FormBytes("AABBCC")  // → "AA BB CC"

// 计算 JMP rel32 指令
MemHelper.CalculateJmpRel32(0x1000, 0x2000)  // → "E9 FB 0F 00 00"
```

### MemoryUtils

```csharp
// 在目标地址附近寻找空闲内存
IntPtr free = MemoryUtils.FindFreeBlockForRegion(processHandle, baseAddr, 256);
```

### Wapi

对 `kernel32.dll` 的 P/Invoke 封装：`VirtualAllocEx`、`VirtualFreeEx`、`VirtualProtectEx`、`SuspendThread`、`ResumeThread`、`ReadProcessMemory`。

## 生成要求

- .NET SDK 8.0+
- 外部 `Memory.dll` 需通过 `<Reference>` 引用
- 目标平台建议 x64（与 Memory.dll 架构一致）

```bash
dotnet build MemoryAOB.csproj
```
