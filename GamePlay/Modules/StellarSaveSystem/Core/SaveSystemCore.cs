using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace GameSaveSystem
{
    internal class ModuleWrapper
    {
        public object ModuleInstance;
        public Func<object> GetSaveData;
        public Action<object> LoadSaveData;
        public Func<bool> IsDirty;
        public Action ClearDirty;
        public Type DataType;
        public string ModuleId;
        public string LastDataHash;
        public byte[] CachedBytes;
    }

    /// <summary>
    /// 存档系统核心调度器
    /// 负责统筹模块注册、数据流转、容错重试与并发控制
    /// </summary>
    public static class SaveSystem
    {
        private static readonly ConcurrentDictionary<string, ModuleWrapper> _modules =
            new ConcurrentDictionary<string, ModuleWrapper>();

        private static SaveSystemConfig _config = new SaveSystemConfig();
        private static volatile IStorageStrategy _storageStrategy;
        private static volatile ISerializationStrategy _serializationStrategy;
        private static volatile IDataProcessor _processorChain;

        private static ReaderWriterLockSlim _configLock = new ReaderWriterLockSlim();

        private static ConcurrentDictionary<int, SemaphoreSlim> _slotLocks =
            new ConcurrentDictionary<int, SemaphoreSlim>();

        private static int _saveCount = 0;
        private static int _loadCount = 0;
        private static int _failedSaveCount = 0;
        private static int _failedLoadCount = 0;

        private const string SAVE_KEY_PREFIX = "save_";
        private const string BACKUP_KEY_PREFIX = "backup_";

        private static string _cachedGameVersion;
        private static string _cachedPlatform;

        #region 生命周期管理与初始化

        // 解决编辑器下 Domain Reload 导致的静态变量残留与死锁问题
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            Dispose();
            _configLock = new ReaderWriterLockSlim();
            _slotLocks = new ConcurrentDictionary<int, SemaphoreSlim>();
            _modules.Clear();
            _config = new SaveSystemConfig();
            _storageStrategy = null;
            _serializationStrategy = null;
            _processorChain = null;
            _saveCount = 0;
            _loadCount = 0;
            _failedSaveCount = 0;
            _failedLoadCount = 0;
        }

        public static void Initialize(SaveSystemConfig config = null)
        {
            _config = config ?? new SaveSystemConfig();
            _cachedGameVersion = Application.version;
            _cachedPlatform = Application.platform.ToString();

            // 确保只注册一次退出事件
            Application.quitting -= Dispose;
            Application.quitting += Dispose;

            Log(
                $"初始化完成 - 版本:{_config.SaveVersion} | 增量保存:{_config.EnableIncrementalSave} | 自动备份:{_config.EnableAutoBackup}");
        }

        public static void SetConfig(SaveSystemConfig config)
        {
            _configLock.EnterWriteLock();
            try
            {
                _config = config ?? new SaveSystemConfig();
                Log("配置已更新");
            }
            finally
            {
                _configLock.ExitWriteLock();
            }
        }

        public static void SetStorageStrategy(IStorageStrategy strategy)
        {
            if (strategy == null) return;

            _configLock.EnterWriteLock();
            try
            {
                _storageStrategy = strategy;
                Log($"存储策略：{strategy.GetType().Name}");
            }
            finally
            {
                _configLock.ExitWriteLock();
            }
        }

        public static void SetSerializationStrategy(ISerializationStrategy strategy)
        {
            if (strategy == null) return;

            _configLock.EnterWriteLock();
            try
            {
                _serializationStrategy = strategy;
                Log($"序列化策略：{strategy.StrategyName}");
            }
            finally
            {
                _configLock.ExitWriteLock();
            }
        }

        public static void SetProcessorChain(IDataProcessor processor)
        {
            _configLock.EnterWriteLock();
            try
            {
                _processorChain = processor;
                Log("数据处理器链已设置");
            }
            finally
            {
                _configLock.ExitWriteLock();
            }
        }

        #endregion

        #region 模块管理

        public static void Register<T>(ISaveModule<T> module) where T : class
        {
            if (module == null || string.IsNullOrEmpty(module.ModuleId)) return;

            var wrapper = new ModuleWrapper
            {
                ModuleInstance = module,
                ModuleId = module.ModuleId,
                DataType = typeof(T),
                GetSaveData = () => module.GetSaveData(),
                LoadSaveData = (data) => module.LoadSaveData((T)data),
                IsDirty = () => module.IsDirty(),
                ClearDirty = () => module.ClearDirty(),
                LastDataHash = null,
                CachedBytes = null
            };

            _modules.AddOrUpdate(module.ModuleId, wrapper, (key, oldValue) => wrapper);
            Log($"模块注册：{module.ModuleId} ({typeof(T).Name})");
        }

        public static void Unregister(string moduleId) => _modules.TryRemove(moduleId, out _);

        public static int GetModuleCount() => _modules.Count;

        public static string[] GetAllModuleIds() => _modules.Keys.ToArray();

        #endregion

        #region 核心调度

        public static async Task<bool> SaveAsync(int slot = 0, bool forceFullSave = false,
            CancellationToken cancellationToken = default)
        {
            var slotLock = GetSlotLock(slot);
            await slotLock.WaitAsync(cancellationToken);

            try
            {
                _configLock.EnterReadLock();
                SaveSystemConfig config = _config;
                IStorageStrategy storage = _storageStrategy;
                ISerializationStrategy serialization = _serializationStrategy;
                IDataProcessor processor = _processorChain;
                _configLock.ExitReadLock();

                if (!ValidateStrategies(storage, serialization)) return false;
                if (_modules.Count == 0) return false;

                Log($"========== 开始保存（槽位 {slot}）==========");

                for (int attempt = 1; attempt <= config.RetryCount; attempt++)
                {
                    try
                    {
                        bool success = await SaveInternalAsync(slot, forceFullSave, config, storage, serialization,
                            processor, cancellationToken);

                        if (success)
                        {
                            Interlocked.Increment(ref _saveCount);
                            Log($"========== 保存成功（槽位 {slot}，总计 {_saveCount} 次）==========");
                            return true;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    // 仅对不可控的底层 I/O 或存储异常进行重试
                    catch (Exception e) when (e is IOException || e is StorageException)
                    {
                        if (attempt < config.RetryCount)
                        {
                            LogWarning(
                                $"底层 I/O 异常，{config.RetryDelayMs}ms 后重试（{attempt}/{config.RetryCount}）：{e.Message}");
                            await Task.Delay(config.RetryDelayMs, cancellationToken);
                        }
                        else
                        {
                            LogError($"保存失败（已重试 {config.RetryCount} 次）：{e.Message}\n{e.StackTrace}");
                            Interlocked.Increment(ref _failedSaveCount);
                            throw;
                        }
                    }
                    // 业务逻辑异常（如空指针、序列化失败）直接阻断，防止脏数据持续写入
                    catch (Exception e)
                    {
                        LogError($"保存过程发生致命业务异常，已阻断管线：{e.Message}\n{e.StackTrace}");
                        Interlocked.Increment(ref _failedSaveCount);
                        throw;
                    }
                }

                return false;
            }
            finally
            {
                slotLock.Release();
            }
        }

        private static async Task<bool> SaveInternalAsync(int slot, bool forceFullSave, SaveSystemConfig config,
            IStorageStrategy storage, ISerializationStrategy serialization, IDataProcessor processor,
            CancellationToken cancellationToken)
        {
            var container = new SaveContainer();
            container.Metadata.Version = config.SaveVersion;
            container.Metadata.GameVersion = _cachedGameVersion;
            container.Metadata.Platform = _cachedPlatform;

            int skippedModuleCount = 0;
            var pendingModules = new List<(ModuleWrapper wrapper, object data)>();

            // 1. 主线程极速收集快照（不阻塞）
            foreach (var kvp in _modules)
            {
                var wrapper = kvp.Value;

                if (!forceFullSave && config.EnableIncrementalSave && !wrapper.IsDirty() && wrapper.CachedBytes != null)
                {
                    container.AddModule(wrapper.ModuleId, wrapper.CachedBytes, wrapper.LastDataHash);
                    skippedModuleCount++;
                    continue;
                }

                object saveData = wrapper.GetSaveData();
                if (saveData != null)
                {
                    pendingModules.Add((wrapper, saveData));
                }
            }

            if (pendingModules.Count == 0 && skippedModuleCount > 0 && storage.Exists(GetSaveKey(slot)))
            {
                Log($"所有模块都未变化，跳过物理磁盘写入（跳过 {skippedModuleCount} 个模块）");
                return true;
            }

            // 2. 将所有耗时的序列化、加密、压缩、IO操作全部扔进工作线程
            bool success = await Task.Run(() =>
            {
                // 模块级序列化
                foreach (var item in pendingModules)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] moduleBytes = serialization.Serialize(item.data, item.wrapper.DataType);
                    string dataHash = ComputeHash(moduleBytes);

                    item.wrapper.CachedBytes = moduleBytes;
                    item.wrapper.LastDataHash = dataHash;

                    container.AddModule(item.wrapper.ModuleId, moduleBytes, dataHash);
                }

                container.Metadata.ModuleCount = pendingModules.Count + skippedModuleCount;
                container.Metadata.ModifiedTime = DateTime.UtcNow;

                // 容器级序列化与加工
                byte[] containerBytes = serialization.Serialize(container, typeof(SaveContainer));
                byte[] processedData = processor != null ? processor.Process(containerBytes) : containerBytes;

                container.Metadata.Size = processedData.Length;
                container.Metadata.Checksum = ComputeHash(processedData);

                string saveKey = GetSaveKey(slot);

                if (config.EnableAutoBackup && storage.Exists(saveKey))
                {
                    storage.Backup(saveKey, GetBackupKey(slot));
                }

                return storage.Save(saveKey, processedData);
            }, cancellationToken);

            if (!success) throw new StorageException("存储保存失败", GetSaveKey(slot));

            // 3. 仅对本次真正参与了序列化的模块清空脏标记
            foreach (var item in pendingModules)
            {
                item.wrapper.ClearDirty?.Invoke();
            }

            return true;
        }

        public static async Task<bool> LoadAsync(int slot = 0, CancellationToken cancellationToken = default)
        {
            var slotLock = GetSlotLock(slot);
            await slotLock.WaitAsync(cancellationToken);

            try
            {
                _configLock.EnterReadLock();
                SaveSystemConfig config = _config;
                IStorageStrategy storage = _storageStrategy;
                ISerializationStrategy serialization = _serializationStrategy;
                IDataProcessor processor = _processorChain;
                _configLock.ExitReadLock();

                if (!ValidateStrategies(storage, serialization) || _modules.Count == 0) return false;

                Log($"========== 开始加载（槽位 {slot}）==========");

                for (int attempt = 1; attempt <= config.RetryCount; attempt++)
                {
                    try
                    {
                        bool success = await LoadInternalAsync(slot, config, storage, serialization, processor,
                            cancellationToken);

                        if (success)
                        {
                            Interlocked.Increment(ref _loadCount);
                            Log($"========== 加载成功（槽位 {slot}，总计 {_loadCount} 次）==========");
                            return true;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    // 仅对底层 I/O 异常尝试从备份恢复
                    catch (Exception e) when (e is IOException || e is StorageException || e is ValidationException)
                    {
                        if (attempt < config.RetryCount)
                        {
                            LogWarning($"加载失败，尝试从备份恢复（{attempt}/{config.RetryCount}）：{e.Message}");
                            if (storage.Exists(GetBackupKey(slot)))
                            {
                                storage.Restore(GetBackupKey(slot), GetSaveKey(slot));
                                await Task.Delay(config.RetryDelayMs, cancellationToken);
                            }
                            else throw;
                        }
                        else
                        {
                            LogError($"加载失败（已重试 {config.RetryCount} 次）：{e.Message}\n{e.StackTrace}");
                            Interlocked.Increment(ref _failedLoadCount);
                            throw;
                        }
                    }
                    // 业务异常直接阻断
                    catch (Exception e)
                    {
                        LogError($"加载过程发生致命业务异常，已阻断管线：{e.Message}\n{e.StackTrace}");
                        Interlocked.Increment(ref _failedLoadCount);
                        throw;
                    }
                }

                return false;
            }
            finally
            {
                slotLock.Release();
            }
        }

        private static async Task<bool> LoadInternalAsync(int slot, SaveSystemConfig config, IStorageStrategy storage,
            ISerializationStrategy serialization, IDataProcessor processor, CancellationToken cancellationToken)
        {
            string saveKey = GetSaveKey(slot);

            // 将反序列化和解密解压也完全放入工作线程
            var result = await Task.Run(() =>
            {
                byte[] processedData = storage.Load(saveKey);
                if (processedData == null || processedData.Length == 0) return null;

                byte[] containerBytes = processor != null ? processor.Unprocess(processedData) : processedData;
                return (SaveContainer)serialization.Deserialize(containerBytes, typeof(SaveContainer));
            }, cancellationToken);

            if (result == null) throw new StorageException($"槽位 {slot} 不存在或数据为空", saveKey);

            if (result.Metadata.Version != config.SaveVersion)
            {
                LogWarning($"存档版本不匹配：期望 {config.SaveVersion}，实际 {result.Metadata.Version}");
            }

            int loadedCount = 0;

            foreach (var kvp in _modules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var wrapper = kvp.Value;

                if (!result.HasModule(wrapper.ModuleId)) continue;

                byte[] moduleBytes = result.GetModuleData(wrapper.ModuleId);

                // 模块级反序列化和 Hash 计算放入工作线程
                var deserializeResult = await Task.Run(() =>
                {
                    object data = serialization.Deserialize(moduleBytes, wrapper.DataType);
                    string hash = ComputeHash(moduleBytes);
                    return (data, hash);
                }, cancellationToken);

                wrapper.LoadSaveData(deserializeResult.data);
                wrapper.CachedBytes = moduleBytes;
                wrapper.LastDataHash = deserializeResult.hash;

                loadedCount++;
            }

            Log($"模块加载完成：成功 {loadedCount} 个");
            return true;
        }

        #endregion

        #region 辅助功能

        public static async Task<bool> DeleteAsync(int slot)
        {
            var slotLock = GetSlotLock(slot);
            await slotLock.WaitAsync();

            try
            {
                _configLock.EnterReadLock();
                IStorageStrategy storage = _storageStrategy;
                _configLock.ExitReadLock();

                if (storage == null) return false;

                bool success = await Task.Run(() => storage.Delete(GetSaveKey(slot)));
                if (success) Log($"删除槽位 {slot} 成功");

                return success;
            }
            finally
            {
                slotLock.Release();
            }
        }

        public static bool Exists(int slot)
        {
            _configLock.EnterReadLock();
            try
            {
                return _storageStrategy != null && _storageStrategy.Exists(GetSaveKey(slot));
            }
            finally
            {
                _configLock.ExitReadLock();
            }
        }

        public static int[] GetAllSlots()
        {
            _configLock.EnterReadLock();
            try
            {
                if (_storageStrategy == null) return new int[0];

                return _storageStrategy.GetAllKeys()
                    .Where(k => k.StartsWith(SAVE_KEY_PREFIX))
                    .Select(k => k.Substring(SAVE_KEY_PREFIX.Length))
                    .Where(s => int.TryParse(s, out _))
                    .Select(int.Parse)
                    .OrderBy(slot => slot)
                    .ToArray();
            }
            finally
            {
                _configLock.ExitReadLock();
            }
        }

        public static void ClearDirtyFlags()
        {
            foreach (var wrapper in _modules.Values) wrapper.ClearDirty?.Invoke();
        }

        public static (int saveCount, int loadCount, int failedSaves, int failedLoads, int moduleCount) GetStatistics()
        {
            return (_saveCount, _loadCount, _failedSaveCount, _failedLoadCount, _modules.Count);
        }

        #endregion

        #region 内部工具与日志

        private static bool ValidateStrategies(IStorageStrategy storage, ISerializationStrategy serialization)
        {
            if (storage == null || serialization == null)
            {
                LogError("存储或序列化策略未设置，操作终止");
                return false;
            }

            return true;
        }

        private static string GetSaveKey(int slot) => $"{SAVE_KEY_PREFIX}{slot}";
        private static string GetBackupKey(int slot) => $"{BACKUP_KEY_PREFIX}{slot}";

        private static SemaphoreSlim GetSlotLock(int slot) => _slotLocks.GetOrAdd(slot, _ => new SemaphoreSlim(1, 1));

        private static string ComputeHash(byte[] data)
        {
            using (var sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static void Log(string message) => Debug.Log($"[SaveSystem] {message}");
        private static void LogWarning(string message) => Debug.LogWarning($"[SaveSystem] {message}");
        private static void LogError(string message) => Debug.LogError($"[SaveSystem] {message}");

        public static void Dispose()
        {
            _configLock?.Dispose();
            if (_slotLocks != null)
            {
                foreach (var slotLock in _slotLocks.Values) slotLock?.Dispose();
                _slotLocks.Clear();
            }

            _modules?.Clear();
        }

        #endregion
    }
}