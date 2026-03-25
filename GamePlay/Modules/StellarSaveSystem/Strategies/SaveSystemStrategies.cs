using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace GameSaveSystem
{
    #region 序列化策略

    /// <summary>
    /// Newtonsoft.Json 序列化策略
    /// 负责对象与字节流的相互转换
    /// </summary>
    public class NewtonsoftJsonStrategy : ISerializationStrategy
    {
        public string StrategyName => "Newtonsoft.Json";
        private readonly JsonSerializerSettings _settings;

        public NewtonsoftJsonStrategy(bool prettyPrint = false, TypeNameHandling typeHandling = TypeNameHandling.Auto)
        {
            _settings = new JsonSerializerSettings
            {
                Formatting = prettyPrint ? Formatting.Indented : Formatting.None,
                TypeNameHandling = typeHandling,
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                NullValueHandling = NullValueHandling.Include,
                DefaultValueHandling = DefaultValueHandling.Include,
                DateFormatString = "yyyy-MM-dd HH:mm:ss",
                PreserveReferencesHandling = PreserveReferencesHandling.Objects,
                Error = (sender, args) =>
                {
                    Debug.LogError($"[{StrategyName}] 序列化错误：{args.ErrorContext.Error.Message}");
                    args.ErrorContext.Handled = true;
                }
            };
        }

        public byte[] Serialize(object obj, Type type)
        {
            try
            {
                string json = JsonConvert.SerializeObject(obj, type, _settings);
                return Encoding.UTF8.GetBytes(json);
            }
            catch (Exception e)
            {
                Debug.LogError($"[{StrategyName}] 序列化失败 - {e.Message}");
                throw new SerializationException($"序列化失败：{type.Name}", type, e);
            }
        }

        public object Deserialize(byte[] data, Type type)
        {
            try
            {
                string json = Encoding.UTF8.GetString(data);
                return JsonConvert.DeserializeObject(json, type, _settings);
            }
            catch (Exception e)
            {
                Debug.LogError($"[{StrategyName}] 反序列化失败 - {e.Message}");
                throw new SerializationException($"反序列化失败：{type.Name}", type, e);
            }
        }

        public byte[] Serialize<T>(T obj) => Serialize(obj, typeof(T));
        public T Deserialize<T>(byte[] data) => (T)Deserialize(data, typeof(T));
    }

    #endregion

    #region 存储策略

    /// <summary>
    /// 本地文件存储策略
    /// 仅负责纯粹的物理读写与原子操作，剥离业务容错逻辑
    /// </summary>
    public class LocalFileStorage : IStorageStrategy
    {
        private readonly string _savePath;
        private const string SAVE_FOLDER = "Saves";
        private const string BACKUP_FOLDER = "Backups";
        private const string TEMP_EXTENSION = ".tmp";
        private const string FILE_EXTENSION = ".dat";
        private const string METADATA_EXTENSION = ".meta";
        private readonly int _maxBackups;

        public LocalFileStorage(int maxBackups = 3)
        {
            _savePath = Path.Combine(Application.persistentDataPath, SAVE_FOLDER);
            _maxBackups = maxBackups;

            Directory.CreateDirectory(_savePath);
            if (_maxBackups > 0)
            {
                Directory.CreateDirectory(Path.Combine(_savePath, BACKUP_FOLDER));
            }

            Debug.Log($"[本地存储] 初始化完成 - 路径:{_savePath} | 最大备份:{_maxBackups}");
        }

        public bool Save(string key, byte[] data)
        {
            try
            {
                string filePath = GetFilePath(key);
                string tempPath = filePath + TEMP_EXTENSION;

                if (File.Exists(filePath) && _maxBackups > 0)
                {
                    BackupInternal(key);
                }

                File.WriteAllBytes(tempPath, data);

                byte[] verify = File.ReadAllBytes(tempPath);
                if (verify.Length != data.Length)
                {
                    throw new StorageException("写入校验失败：文件大小不匹配", key);
                }

                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }

                File.Move(tempPath, filePath);

                SaveMetadata(key, data);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 保存失败：{e.Message}");
                throw new StorageException($"保存失败：{e.Message}", key, e);
            }
        }

        public byte[] Load(string key)
        {
            try
            {
                string filePath = GetFilePath(key);
                if (!File.Exists(filePath))
                {
                    Debug.LogWarning($"[本地存储] 文件不存在：{Path.GetFileName(filePath)}");
                    return null;
                }

                byte[] data = File.ReadAllBytes(filePath);

                // 校验失败直接抛出异常，由上层 SaveSystem 决定是否执行备份恢复
                if (!VerifyMetadata(key, data))
                {
                    throw new StorageException("元数据校验失败，文件可能已损坏", key);
                }

                return data;
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 加载失败：{e.Message}");
                throw new StorageException($"加载失败：{e.Message}", key, e);
            }
        }

        public bool Delete(string key)
        {
            try
            {
                string filePath = GetFilePath(key);
                string metaPath = GetMetadataPath(key);
                bool deleted = false;

                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                    deleted = true;
                }

                if (File.Exists(metaPath))
                {
                    File.Delete(metaPath);
                }

                DeleteAllBackups(key);
                return deleted;
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 删除失败：{e.Message}");
                return false;
            }
        }

        public bool Exists(string key) => File.Exists(GetFilePath(key));

        public string[] GetAllKeys()
        {
            try
            {
                if (!Directory.Exists(_savePath)) return new string[0];
                return Directory.GetFiles(_savePath, $"*{FILE_EXTENSION}")
                    .Select(Path.GetFileNameWithoutExtension)
                    .ToArray();
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 获取存档列表失败：{e.Message}");
                return new string[0];
            }
        }

        public bool Backup(string key, string backupKey)
        {
            try
            {
                string sourcePath = GetFilePath(key);
                string backupPath = GetBackupPath(backupKey);

                if (!File.Exists(sourcePath)) return false;

                File.Copy(sourcePath, backupPath, true);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 备份失败：{e.Message}");
                return false;
            }
        }

        public bool Restore(string backupKey, string key)
        {
            try
            {
                string backupPath = GetBackupPath(backupKey);
                string targetPath = GetFilePath(key);

                if (!File.Exists(backupPath)) return false;

                File.Copy(backupPath, targetPath, true);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[本地存储] 恢复备份失败：{e.Message}");
                return false;
            }
        }

        private void BackupInternal(string key)
        {
            if (_maxBackups <= 0) return;
            try
            {
                string sourcePath = GetFilePath(key);
                if (!File.Exists(sourcePath)) return;

                string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string backupKey = $"{key}.backup_{timestamp}";
                string backupPath = GetBackupPath(backupKey);

                File.Copy(sourcePath, backupPath, true);
                CleanOldBackups(key);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[本地存储] 自动备份失败（不影响保存）：{e.Message}");
            }
        }

        private void CleanOldBackups(string key)
        {
            try
            {
                string backupDir = Path.Combine(_savePath, BACKUP_FOLDER);
                string pattern = $"{key}.backup_*{FILE_EXTENSION}";
                var backups = Directory.GetFiles(backupDir, pattern)
                    .OrderByDescending(File.GetCreationTime)
                    .ToArray();

                for (int i = _maxBackups; i < backups.Length; i++)
                {
                    File.Delete(backups[i]);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[本地存储] 清理备份失败：{e.Message}");
            }
        }

        private void DeleteAllBackups(string key)
        {
            try
            {
                string backupDir = Path.Combine(_savePath, BACKUP_FOLDER);
                string pattern = $"{key}.backup_*{FILE_EXTENSION}";
                foreach (var file in Directory.GetFiles(backupDir, pattern))
                {
                    File.Delete(file);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[本地存储] 删除备份失败：{e.Message}");
            }
        }

        private void SaveMetadata(string key, byte[] data)
        {
            try
            {
                var metadata = new SaveMetadata
                {
                    Size = data.Length,
                    Checksum = ComputeHash(data),
                    ModifiedTime = DateTime.UtcNow
                };
                string metaPath = GetMetadataPath(key);
                string json = JsonUtility.ToJson(metadata, true);
                File.WriteAllText(metaPath, json);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[本地存储] 保存元数据失败：{e.Message}");
            }
        }

        private bool VerifyMetadata(string key, byte[] data)
        {
            try
            {
                string metaPath = GetMetadataPath(key);
                if (!File.Exists(metaPath)) return true;

                string json = File.ReadAllText(metaPath);
                var metadata = JsonUtility.FromJson<SaveMetadata>(json);

                if (metadata.Size != data.Length) return false;

                string actualHash = ComputeHash(data);
                if (metadata.Checksum != actualHash) return false;

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[本地存储] 校验元数据失败：{e.Message}");
                return true;
            }
        }

        private string ComputeHash(byte[] data)
        {
            using (var sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(data);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash)
                {
                    sb.Append(b.ToString("x2"));
                }

                return sb.ToString();
            }
        }

        private string GetFilePath(string key) => Path.Combine(_savePath, key + FILE_EXTENSION);
        private string GetBackupPath(string key) => Path.Combine(_savePath, BACKUP_FOLDER, key + FILE_EXTENSION);
        private string GetMetadataPath(string key) => Path.Combine(_savePath, key + METADATA_EXTENSION);
    }

    #endregion
}