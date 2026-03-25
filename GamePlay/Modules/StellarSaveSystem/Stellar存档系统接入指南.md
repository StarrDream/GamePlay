# Stellar 存档系统接入指南

本文档旨在指导业务开发人员快速、规范地将业务数据接入到底层存档系统中。本系统采用严格的 Model-Service-View 分层心智设计，彻底摒弃反射，支持原子写入、自动备份与增量保存。

---

## 1. 核心架构与设计原则

- **面向接口编程**：业务层必须通过实现 `ISaveModule<T>` 契约来接入管线，系统不关心具体的数据结构。
- **零反射开销**：底层采用泛型委托缓存，极大地缓解了 GC 压力和 CPU 峰值消耗。
- **增量保存 (Incremental Save)**：通过 `IsDirty` 标记，系统在保存时会自动跳过未发生变更的模块，减少 I/O 负担。
- **主线程安全**：所有耗时的序列化、加密、压缩及 I/O 操作均在工作线程 (`Task.Run`) 中异步执行，绝不引发主线程卡顿。

---

## 2. 快速接入指南 (Step by Step)

### 第一步：定义纯粹的数据结构 (Model)
数据类应保持纯净，仅包含字段和属性，不包含任何业务逻辑。必须标记 `[Serializable]`。

```csharp
[Serializable]
public class InventoryData
{
    public int Coins;
    public List<string> ItemIds = new List<string>();
}
```

### 第二步：实现模块契约 (Service)
创建一个管理类实现 `ISaveModule<T>` 接口。该类负责维护数据状态，并向底层提供数据快照。

```csharp
public class InventorySaveModule : ISaveModule<InventoryData>
{
    // 必须保证全工程唯一
    public string ModuleId => "InventoryModule";
    
    private InventoryData _data = new InventoryData();
    private bool _isDirty = false;

    // 供底层获取当前数据进行序列化
    public InventoryData GetSaveData() => _data;

    // 供底层反序列化后覆盖当前状态
    public void LoadSaveData(InventoryData data)
    {
        if (data == null) return;
        _data = data;
        _isDirty = false; // 加载后重置脏标记
    }

    // 决定本次 Save 周期是否需要将此模块写入磁盘
    public bool IsDirty() => _isDirty;

    // --- 业务逻辑 ---
    public void AddCoin(int amount)
    {
        _data.Coins += amount;
        _isDirty = true; // 状态变更，标记为脏
    }
}
```

### 第三步：管线初始化与模块注册 (Initialization)
在游戏的入口脚本（如 `GameManager` 或 `Bootstrap`）中，完成系统的初始化配置与模块注册。

```csharp
// 1. 基础配置
var config = new SaveSystemConfig 
{ 
    EnableIncrementalSave = true, 
    SaveVersion = 1 
};
SaveSystem.Initialize(config);

// 2. 注入策略 (存储与序列化)
SaveSystem.SetStorageStrategy(new LocalFileStorage(maxBackups: 3));
SaveSystem.SetSerializationStrategy(new NewtonsoftJsonStrategy());

// 3. 构建并注入数据处理器链 (校验 -> 加密 -> 压缩)
var chain = new ProcessorChainBuilder()
    .AddValidation()
    .AddEncryption("Your_Secret_Key_Here", 256)
    .AddCompression()
    .Build();
SaveSystem.SetProcessorChain(chain);

// 4. 注册业务模块
var inventoryModule = new InventorySaveModule();
SaveSystem.Register(inventoryModule);
```

### 第四步：触发存取流转
在合适的时机（如切场景、自动保存节点、玩家点击保存按钮）调用异步存取接口。

```csharp
// 保存到槽位 1
bool isSaved = await SaveSystem.SaveAsync(slot: 1);
if(isSaved) Debug.Log("保存成功");

// 从槽位 1 读取
bool isLoaded = await SaveSystem.LoadAsync(slot: 1);
if(isLoaded) Debug.Log("读取成功");
```

---

## 3. 高级特性说明

### 3.1 自动备份与防损坏机制
底层 `LocalFileStorage` 实现了**原子写入**。在覆盖旧存档前，会先写入 `.tmp` 文件并进行完整性校验。
如果配置了 `maxBackups > 0`，每次成功保存前，系统会自动将上一次的存档转移至 `Backups` 文件夹。当 `LoadAsync` 遭遇数据损坏或校验失败时，系统会自动捕获异常并尝试从最近的备份中进行回滚恢复。

### 3.2 处理器链 (Processor Chain) 的顺序
处理器链采用责任链模式，执行顺序严格遵循：
- **保存时 (Process)**：按添加顺序执行。推荐顺序：`校验(Validation)` -> `加密(Encryption)` -> `压缩(Compression)`。
- **读取时 (Unprocess)**：系统会自动逆向执行。

### 3.3 存档槽位管理
系统支持多存档槽位管理，槽位以 `int` 区分。
```csharp
// 获取当前所有存在的存档槽位
int[] existingSlots = SaveSystem.GetAllSlots();

// 检查特定槽位是否存在
bool hasSave = SaveSystem.Exists(slot: 1);

// 删除特定槽位（包含其备份）
await SaveSystem.DeleteAsync(slot: 1);
```

## 4. 常见问题排查

- **Q: 为什么修改了数据，但存档文件大小没有变化？**
  A: 请检查业务模块中修改数据后，是否正确将 `_isDirty` 设为了 `true`。如果开启了增量保存且未标记脏数据，系统会跳过该模块的序列化。
- **Q: 报错 "存储层返回保存失败" 或 "写入校验失败"**
  A: 通常是因为磁盘空间不足，或者目标路径没有写入权限。请检查操作系统的 I/O 状态。