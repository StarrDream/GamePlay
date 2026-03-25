using System;
using System.Collections.Generic;

namespace GameSaveSystem
{
    #region 核心契约接口

    /// <summary>
    /// 存档模块接口
    /// 业务层实现此接口以接入存档系统
    /// </summary>
    public interface ISaveModule<T> where T : class
    {
        string ModuleId { get; }
        T GetSaveData();
        void LoadSaveData(T data);
        bool IsDirty() => true;

        /// <summary>
        /// 底层保存成功后的回调，用于业务层重置脏标记
        /// 默认空实现，兼容旧代码
        /// </summary>
        void ClearDirty()
        {
        }
    }

    /// <summary>
    /// 存储策略接口
    /// 负责底层数据的物理读写，不包含业务容错逻辑
    /// </summary>
    public interface IStorageStrategy
    {
        bool Save(string key, byte[] data);
        byte[] Load(string key);
        bool Delete(string key);
        bool Exists(string key);
        string[] GetAllKeys();
        bool Backup(string key, string backupKey);
        bool Restore(string backupKey, string key);
    }

    /// <summary>
    /// 序列化策略接口
    /// 负责对象与字节流的相互转换
    /// </summary>
    public interface ISerializationStrategy
    {
        string StrategyName { get; }
        byte[] Serialize(object obj, Type type);
        object Deserialize(byte[] data, Type type);
        byte[] Serialize<T>(T obj);
        T Deserialize<T>(byte[] data);
    }

    /// <summary>
    /// 数据处理器接口
    /// 负责字节流的加工（压缩、加密、校验等）
    /// </summary>
    public interface IDataProcessor
    {
        void SetNext(IDataProcessor next);
        byte[] Process(byte[] data);
        byte[] Unprocess(byte[] data);
    }

    #endregion

    #region 异常定义

    public class SaveSystemException : Exception
    {
        public SaveSystemException(string message) : base(message)
        {
        }

        public SaveSystemException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    public class SerializationException : SaveSystemException
    {
        public Type TargetType { get; }

        public SerializationException(string message, Type type) : base(message) => TargetType = type;

        public SerializationException(string message, Type type, Exception inner) : base(message, inner) =>
            TargetType = type;
    }

    public class StorageException : SaveSystemException
    {
        public string Key { get; }

        public StorageException(string message, string key) : base(message) => Key = key;

        public StorageException(string message, string key, Exception inner) : base(message, inner) => Key = key;
    }

    public class ValidationException : SaveSystemException
    {
        public ValidationException(string message) : base(message)
        {
        }

        public ValidationException(string message, Exception inner) : base(message, inner)
        {
        }
    }

    #endregion

    #region 配置与元数据

    public class SaveSystemConfig
    {
        public bool EnableIncrementalSave = true;
        public bool EnableAutoBackup = true;
        public int RetryCount = 3;
        public int RetryDelayMs = 500;
        public bool VerboseLogging = true;
        public int SaveVersion = 1;
    }

    [Serializable]
    public class SaveMetadata
    {
        public int Version = 1;
        public DateTime CreatedTime;
        public DateTime ModifiedTime;
        public string GameVersion;
        public string Platform;
        public long Size;
        public string Checksum;
        public int ModuleCount;
        public Dictionary<string, string> Tags = new Dictionary<string, string>();

        public SaveMetadata()
        {
            CreatedTime = DateTime.UtcNow;
            ModifiedTime = DateTime.UtcNow;
            GameVersion = "Unknown";
            Platform = "Unknown";
        }

        public string GetFriendlyTime()
        {
            var localTime = ModifiedTime.ToLocalTime();
            var span = DateTime.Now - localTime;

            if (span.TotalMinutes < 1) return "刚刚";
            if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} 分钟前";
            if (span.TotalDays < 1) return $"{(int)span.TotalHours} 小时前";
            if (span.TotalDays < 7) return $"{(int)span.TotalDays} 天前";

            return localTime.ToString("yyyy-MM-dd HH:mm");
        }

        public override string ToString() =>
            $"[存档元数据] 版本:{Version} | 时间:{GetFriendlyTime()} | 大小:{Size / 1024}KB | 模块:{ModuleCount}";
    }

    [Serializable]
    public class SaveContainer
    {
        public SaveMetadata Metadata = new SaveMetadata();

        // 采用字典替代 List，实现 O(1) 查询并消除反序列化时的闭包 GC Alloc
        public Dictionary<string, ModuleEntry> Modules = new Dictionary<string, ModuleEntry>();

        [Serializable]
        public class ModuleEntry
        {
            public string ModuleId;
            public byte[] Data;
            public string DataHash;

            public ModuleEntry()
            {
            }

            public ModuleEntry(string id, byte[] data, string hash = null)
            {
                ModuleId = id;
                Data = data;
                DataHash = hash;
            }
        }

        public void AddModule(string id, byte[] data, string hash = null)
        {
            Modules[id] = new ModuleEntry(id, data, hash);
        }

        public byte[] GetModuleData(string id)
        {
            if (Modules.TryGetValue(id, out var entry))
            {
                return entry.Data;
            }

            return null;
        }

        public bool HasModule(string id) => Modules.ContainsKey(id);
    }

    #endregion
}