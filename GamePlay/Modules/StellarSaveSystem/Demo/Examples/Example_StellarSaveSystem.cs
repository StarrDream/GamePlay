using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace GameSaveSystem.Examples
{
    #region 数据定义

    [Serializable]
    public class PlayerData
    {
        public string Name;
        public int Level;
        public float Health;
        public Vector3 Position;
        public List<string> Inventory = new List<string>();
    }

    [Serializable]
    public class GameSettingsData
    {
        public float MasterVolume = 1.0f;
        public float MusicVolume = 0.8f;
        public float SfxVolume = 0.8f;
        public string Language = "zh-CN";
    }

    #endregion

    #region 模块实现

    public class PlayerSaveModule : ISaveModule<PlayerData>
    {
        public string ModuleId => "PlayerModule";

        private PlayerData _currentData = new PlayerData
        {
            Name = "新玩家",
            Level = 1,
            Health = 100,
            Position = Vector3.zero
        };

        private bool _isDirty = false;

        public PlayerData GetSaveData() => _currentData;

        public void LoadSaveData(PlayerData data)
        {
            if (data == null) return;
            _currentData = data;
            _isDirty = false;
        }

        public bool IsDirty() => _isDirty;

        public void ClearDirty() => _isDirty = false;

        public void SetPlayerName(string newName)
        {
            if (string.IsNullOrEmpty(newName)) return;
            _currentData.Name = newName;
            _isDirty = true;
        }

        public void LevelUp()
        {
            _currentData.Level++;
            _isDirty = true;
        }

        public void TakeDamage(float damage)
        {
            _currentData.Health -= damage;
            _isDirty = true;
        }

        public void AddRandomItem()
        {
            _currentData.Inventory.Add($"物品_{UnityEngine.Random.Range(1000, 9999)}");
            _isDirty = true;
        }
    }

    public class SettingsSaveModule : ISaveModule<GameSettingsData>
    {
        public string ModuleId => "SettingsModule";

        private GameSettingsData _currentData = new GameSettingsData();
        private bool _isDirty = false;

        public GameSettingsData GetSaveData() => _currentData;

        public void LoadSaveData(GameSettingsData data)
        {
            if (data == null) return;
            _currentData = data;
            _isDirty = false;
        }

        public bool IsDirty() => _isDirty;

        public void ClearDirty() => _isDirty = false;

        public void RandomizeVolume()
        {
            _currentData.MasterVolume = UnityEngine.Random.Range(0f, 1f);
            _currentData.MusicVolume = UnityEngine.Random.Range(0f, 1f);
            _currentData.SfxVolume = UnityEngine.Random.Range(0f, 1f);
            _isDirty = true;
        }
    }

    #endregion

    #region 可视化测试面板 (三列布局)

    public class Example_StellarSaveSystem : MonoBehaviour
    {
        private PlayerSaveModule _playerModule;
        private SettingsSaveModule _settingsModule;

        // 缓存策略引用，用于在 GUI 中逆向解析文件展示明文
        private ISerializationStrategy _serializationStrategy;
        private IDataProcessor _processorChain;

        private int _currentSlot = 1;
        private string _inputName = "测试玩家";
        private string _statusMessage = "系统已就绪";
        private bool _isProcessing = false;
        private Vector2 _scrollLeft;
        private Vector2 _scrollRight;
        private string _filePreview = "暂无数据，请先执行保存或点击刷新。";

        private void Start()
        {
            InitializeSaveSystem();
            RegisterModules();
            RefreshFilePreview();
        }

        private void InitializeSaveSystem()
        {
            var config = new SaveSystemConfig
            {
                EnableIncrementalSave = true,
                EnableAutoBackup = true,
                RetryCount = 3,
                VerboseLogging = true,
                SaveVersion = 2
            };

            SaveSystem.Initialize(config);
            SaveSystem.SetStorageStrategy(new LocalFileStorage(maxBackups: 3));

            _serializationStrategy = new NewtonsoftJsonStrategy(prettyPrint: true);
            SaveSystem.SetSerializationStrategy(_serializationStrategy);

            // 即使开启了最高级别的加密和压缩，右侧面板依然能解析出明文
            _processorChain = new ProcessorChainBuilder()
                .AddValidation(ValidationProcessor.HashAlgorithmType.SHA256, strictMode: true)
                .AddEncryption("CommercialGradePassword_2026", keySize: 256)
                .AddCompression(System.IO.Compression.CompressionLevel.Optimal, minSize: 1024)
                .Build();

            SaveSystem.SetProcessorChain(_processorChain);
        }

        private void RegisterModules()
        {
            _playerModule = new PlayerSaveModule();
            _settingsModule = new SettingsSaveModule();

            SaveSystem.Register(_playerModule);
            SaveSystem.Register(_settingsModule);
        }

        private void OnGUI()
        {
            GUI.skin.label.richText = true;
            GUI.skin.button.richText = true;

            GUILayout.BeginArea(new Rect(20, 20, Screen.width - 40, Screen.height - 40));
            GUILayout.Label("<size=24><b>Stellar 商业级存档系统测试面板</b></size>");
            GUILayout.Space(10);

            GUILayout.BeginHorizontal();
            float colWidth = (Screen.width - 80) / 3f;

            // ================= 左侧：业务数据状态 =================
            GUILayout.BeginVertical("box", GUILayout.Width(colWidth));
            GUILayout.Label("<size=18><b>业务数据状态 (Model)</b></size>");
            GUILayout.Space(10);

            _scrollLeft = GUILayout.BeginScrollView(_scrollLeft);

            var pd = _playerModule.GetSaveData();
            GUILayout.Label(
                $"<b>[PlayerModule]</b> 脏标记: {(_playerModule.IsDirty() ? "<color=red>True</color>" : "<color=green>False</color>")}");
            GUILayout.Label($"名字: {pd.Name} | 等级: {pd.Level} | 生命: {pd.Health}");
            GUILayout.Label($"背包物品数: {pd.Inventory.Count}");

            GUILayout.Space(5);
            GUILayout.BeginHorizontal();
            _inputName = GUILayout.TextField(_inputName, GUILayout.Width(100));
            if (GUILayout.Button("修改名字")) _playerModule.SetPlayerName(_inputName);
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("升级")) _playerModule.LevelUp();
            if (GUILayout.Button("受击")) _playerModule.TakeDamage(10f);
            if (GUILayout.Button("加物品")) _playerModule.AddRandomItem();
            GUILayout.EndHorizontal();

            GUILayout.Space(20);

            var sd = _settingsModule.GetSaveData();
            GUILayout.Label(
                $"<b>[SettingsModule]</b> 脏标记: {(_settingsModule.IsDirty() ? "<color=red>True</color>" : "<color=green>False</color>")}");
            GUILayout.Label($"音量 -> 主:{sd.MasterVolume:F2} 乐:{sd.MusicVolume:F2} 效:{sd.SfxVolume:F2}");

            GUILayout.Space(5);
            if (GUILayout.Button("随机打乱音量配置")) _settingsModule.RandomizeVolume();

            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            // ================= 中间：存档管线操作 =================
            GUILayout.BeginVertical("box", GUILayout.Width(colWidth));
            GUILayout.Label("<size=18><b>存档管线调度 (Service)</b></size>");
            GUILayout.Space(10);

            GUILayout.BeginHorizontal();
            GUILayout.Label("当前操作槽位 (Slot):", GUILayout.Width(120));
            if (int.TryParse(GUILayout.TextField(_currentSlot.ToString(), GUILayout.Width(50)), out int parsedSlot))
            {
                _currentSlot = parsedSlot;
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(10);

            GUI.enabled = !_isProcessing;
            if (GUILayout.Button("<size=16><b>执行保存 (SaveAsync)</b></size>", GUILayout.Height(40))) ExecuteSave();
            GUILayout.Space(5);
            if (GUILayout.Button("<size=16><b>执行读取 (LoadAsync)</b></size>", GUILayout.Height(40))) ExecuteLoad();
            GUILayout.Space(5);
            if (GUILayout.Button("删除当前槽位存档 (DeleteAsync)")) ExecuteDelete();
            GUI.enabled = true;

            GUILayout.Space(20);
            GUILayout.Label("<size=16><b>管线统计信息</b></size>");
            var stats = SaveSystem.GetStatistics();
            GUILayout.Label($"成功保存: {stats.saveCount} | 失败: {stats.failedSaves}");
            GUILayout.Label($"成功读取: {stats.loadCount} | 失败: {stats.failedLoads}");

            GUILayout.Space(20);
            GUILayout.Label("<b>系统状态日志:</b>");
            GUILayout.TextArea(_statusMessage, GUILayout.Height(80));

            if (GUILayout.Button("打开存档所在目录"))
            {
                Application.OpenURL(Application.persistentDataPath + "/Saves");
            }

            GUILayout.EndVertical();

            // ================= 右侧：磁盘文件解析预览 =================
            GUILayout.BeginVertical("box", GUILayout.Width(colWidth));
            GUILayout.Label("<size=18><b>底层数据解析预览 (Decrypted)</b></size>");
            GUILayout.Space(10);

            if (GUILayout.Button("手动刷新解析内容", GUILayout.Height(30)))
            {
                RefreshFilePreview();
            }

            GUILayout.Space(5);
            _scrollRight = GUILayout.BeginScrollView(_scrollRight);
            GUILayout.TextArea(_filePreview, GUILayout.ExpandHeight(true));
            GUILayout.EndScrollView();

            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private async void ExecuteSave()
        {
            _isProcessing = true;
            _statusMessage = $"正在保存槽位 {_currentSlot} ...";

            try
            {
                bool success = await SaveSystem.SaveAsync(_currentSlot);
                _statusMessage = success
                    ? $"[成功] 槽位 {_currentSlot} 保存完毕。\n(若开启增量保存，未修改的模块已使用缓存数据写入)"
                    : $"[失败] 槽位 {_currentSlot} 保存被中止。";

                RefreshFilePreview();
            }
            catch (Exception e)
            {
                _statusMessage = $"[异常] 保存出错: {e.Message}";
            }
            finally
            {
                _isProcessing = false;
            }
        }

        private async void ExecuteLoad()
        {
            _isProcessing = true;
            _statusMessage = $"正在读取槽位 {_currentSlot} ...";

            try
            {
                bool success = await SaveSystem.LoadAsync(_currentSlot);
                _statusMessage = success
                    ? $"[成功] 槽位 {_currentSlot} 读取完毕，数据已覆盖当前状态。"
                    : $"[失败] 槽位 {_currentSlot} 读取被中止（可能文件不存在）。";

                RefreshFilePreview();
            }
            catch (Exception e)
            {
                _statusMessage = $"[异常] 读取出错: {e.Message}";
            }
            finally
            {
                _isProcessing = false;
            }
        }

        private async void ExecuteDelete()
        {
            _isProcessing = true;
            _statusMessage = $"正在删除槽位 {_currentSlot} ...";

            try
            {
                bool success = await SaveSystem.DeleteAsync(_currentSlot);
                _statusMessage = success
                    ? $"[成功] 槽位 {_currentSlot} 及其备份已彻底删除。"
                    : $"[失败] 槽位 {_currentSlot} 删除失败（可能文件不存在）。";

                RefreshFilePreview();
            }
            finally
            {
                _isProcessing = false;
            }
        }

        /// <summary>
        /// 核心解析逻辑：模拟管线逆向解包，将加密压缩的二进制文件还原为可读明文
        /// </summary>
        private void RefreshFilePreview()
        {
            string path = Path.Combine(Application.persistentDataPath, "Saves", $"save_{_currentSlot}.dat");

            if (!File.Exists(path))
            {
                _filePreview = $"文件不存在：\n{path}\n\n请先在中间面板点击 [执行保存]。";
                return;
            }

            try
            {
                // 1. 读取物理二进制文件
                byte[] rawData = File.ReadAllBytes(path);

                // 2. 逆向执行处理器链（解压 -> 解密 -> 校验）
                byte[] containerBytes = _processorChain != null ? _processorChain.Unprocess(rawData) : rawData;

                // 3. 反序列化容器
                SaveContainer container =
                    (SaveContainer)_serializationStrategy.Deserialize(containerBytes, typeof(SaveContainer));

                // 4. 组装明文展示字符串
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("========== 存档元数据 (Metadata) ==========");
                sb.AppendLine($"游戏版本: {container.Metadata.GameVersion}");
                sb.AppendLine($"存档版本: {container.Metadata.Version}");
                sb.AppendLine($"修改时间: {container.Metadata.GetFriendlyTime()}");
                sb.AppendLine($"物理大小: {container.Metadata.Size} Bytes");
                sb.AppendLine($"包含模块: {container.Metadata.ModuleCount} 个");
                sb.AppendLine();

                sb.AppendLine("========== 业务模块明文 (Modules) ==========");

                // 适配底层字典结构的遍历
                foreach (var kvp in container.Modules)
                {
                    var mod = kvp.Value;
                    sb.AppendLine($"【模块ID】: {mod.ModuleId}");
                    sb.AppendLine($"【数据Hash】: {mod.DataHash}");

                    // 核心：将 Base64 字节流强制转回 UTF-8 的 JSON 明文
                    string jsonStr = Encoding.UTF8.GetString(mod.Data);
                    sb.AppendLine(jsonStr);
                    sb.AppendLine(new string('-', 40));
                }

                _filePreview = sb.ToString();
            }
            catch (Exception e)
            {
                _filePreview = $"解析文件失败（可能密码错误、文件损坏或未开启对应的解密器）：\n{e.Message}";
            }
        }

        private void OnDestroy()
        {
            SaveSystem.Dispose();
        }
    }

    #endregion
}