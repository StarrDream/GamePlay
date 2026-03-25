using System.Collections.Generic;
using Minimap.Extras;
using Minimap.Interaction;
using Minimap.Markers;
using StellarFramework;
using UnityEngine;
using UnityEngine.UI;

namespace Minimap.Core
{
    /// <summary>
    /// 小地图总管理器
    /// 职责：
    /// 1. 持有地图配置与核心模块引用
    /// 2. 管理 Marker 的注册、更新、回收
    /// 3. 为其他模块提供统一的小地图运行时上下文
    /// 设计意图：
    /// - 我将 Interaction 挂在 Manager 下统一暴露，避免图标层自行寻找全局对象导致依赖失控
    /// - 我维持多对象池策略，避免频繁实例化和销毁 UI 图标带来的 GC 压力
    /// - 我在注册阶段显式透传主玩家标记，保证模式2能正确区分主玩家与普通目标
    /// </summary>
    [DisallowMultipleComponent]
    public class MinimapManager : MonoBehaviour
    {
        public static MinimapManager Instance { get; private set; }

        [Header("核心配置")] public MapConfig mapConfig;

        [Header("模块引用")] public MinimapInteraction interaction;
        public QuestNavigator questNavigator;
        public Image mapBackgroundImage;
        public RectTransform markersContainer;

        [Header("默认预制体")] [Tooltip("如果注册时没有指定Prefab，就使用这个默认图标预制体")]
        public MapMarker defaultMarkerPrefab;

        private readonly Dictionary<MapMarker, Stack<MapMarker>> _pools = new Dictionary<MapMarker, Stack<MapMarker>>();
        private readonly List<MapMarker> _activeMarkers = new List<MapMarker>(64);

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogError($"[MinimapManager] 单例冲突: 当前物体 {name} 将被销毁，已有实例物体为 {Instance.name}");
                Destroy(gameObject);
                return;
            }

            Instance = this;
        }

        private void Start()
        {
            ValidateReferences();
            RefreshMapVisuals();

            if (interaction == null)
            {
                interaction = GetComponentInChildren<MinimapInteraction>();
            }

            if (interaction == null)
            {
                Debug.LogError($"[MinimapManager] 初始化失败: 物体 {name} 未找到 MinimapInteraction");
            }

            if (defaultMarkerPrefab != null)
            {
                PrewarmPool(defaultMarkerPrefab, 5);
            }
        }

        private void Update()
        {
            if (mapConfig == null)
            {
                return;
            }

            for (int i = _activeMarkers.Count - 1; i >= 0; i--)
            {
                MapMarker marker = _activeMarkers[i];
                if (marker == null)
                {
                    _activeMarkers.RemoveAt(i);
                    continue;
                }

                if (!marker.IsValid)
                {
                    RemoveMarker(marker);
                    continue;
                }

                marker.OnGameUpdate();
            }
        }

        public void PrewarmPool(MapMarker prefab, int count)
        {
            if (prefab == null)
            {
                Debug.LogError($"[MinimapManager] 预热对象池失败: 物体 {name} 传入的 prefab 为空，count={count}");
                return;
            }

            if (count <= 0)
            {
                Debug.LogError($"[MinimapManager] 预热对象池失败: 物体 {name} 的 count 非法，count={count}");
                return;
            }

            if (markersContainer == null)
            {
                Debug.LogError($"[MinimapManager] 预热对象池失败: 物体 {name} 缺失 markersContainer 引用");
                return;
            }

            if (!_pools.ContainsKey(prefab))
            {
                _pools[prefab] = new Stack<MapMarker>();
            }

            for (int i = 0; i < count; i++)
            {
                CreateNewMarkerToPool(prefab);
            }
        }

        public MapMarker Register(
            Transform target,
            MapMarker prefabOverride = null,
            Sprite icon = null,
            Color? color = null,
            bool syncRotation = false,
            bool clampToBorder = true,
            bool hideOutOfBounds = false,
            float rotationOffset = 0f,
            bool isMainPlayer = false)
        {
            if (target == null)
            {
                Debug.LogError($"[MinimapManager] 注册图标失败: 物体 {name} 传入的 target 为空");
                return null;
            }

            if (mapConfig == null)
            {
                Debug.LogError($"[MinimapManager] 注册图标失败: 物体 {name} 的 mapConfig 为空，target={target.name}");
                return null;
            }

            if (markersContainer == null)
            {
                Debug.LogError($"[MinimapManager] 注册图标失败: 物体 {name} 的 markersContainer 为空，target={target.name}");
                return null;
            }

            MapMarker prefabToUse = prefabOverride != null ? prefabOverride : defaultMarkerPrefab;
            if (prefabToUse == null)
            {
                Debug.LogError($"[MinimapManager] 注册图标失败: 物体 {name} 没有可用的 Marker Prefab，target={target.name}");
                return null;
            }

            MapMarker marker = Allocate(prefabToUse);
            if (marker == null)
            {
                Debug.LogError(
                    $"[MinimapManager] 注册图标失败: 物体 {name} 从对象池分配失败，prefab={prefabToUse.name}, target={target.name}");
                return null;
            }

            Color finalColor = color ?? Color.white;
            marker.Setup(
                target,
                mapConfig,
                icon,
                finalColor,
                syncRotation,
                clampToBorder,
                hideOutOfBounds,
                rotationOffset,
                isMainPlayer);

            _activeMarkers.Add(marker);
            return marker;
        }

        public void RemoveMarker(MapMarker marker)
        {
            if (marker == null)
            {
                return;
            }

            if (!_activeMarkers.Contains(marker))
            {
                return;
            }

            _activeMarkers.Remove(marker);
            marker.Deactivate();

            if (marker.originPrefab != null && _pools.ContainsKey(marker.originPrefab))
            {
                _pools[marker.originPrefab].Push(marker);
                return;
            }

            Debug.LogError(
                $"[MinimapManager] 回收图标失败: 物体 {name} 找不到对象池来源，marker={marker.name}, originPrefab={marker.originPrefab}");
            Destroy(marker.gameObject);
        }

        public void LoadMapConfig(MapConfig newConfig)
        {
            if (newConfig == null)
            {
                Debug.LogError($"[MinimapManager] 加载地图配置失败: 物体 {name} 传入的 newConfig 为空");
                return;
            }

            mapConfig = newConfig;
            RefreshMapVisuals();
        }

        public void RefreshMapVisuals()
        {
            if (mapConfig == null)
            {
                Debug.LogError($"[MinimapManager] 刷新地图表现失败: 物体 {name} 的 mapConfig 为空");
                return;
            }

            if (mapBackgroundImage != null)
            {
                if (mapConfig.mapSprite != null)
                {
                    mapBackgroundImage.sprite = mapConfig.mapSprite;
                }

                mapBackgroundImage.rectTransform.sizeDelta = new Vector2(mapConfig.mapUIWidth, mapConfig.mapUIHeight);
            }

            if (markersContainer != null)
            {
                markersContainer.sizeDelta = new Vector2(mapConfig.mapUIWidth, mapConfig.mapUIHeight);
                markersContainer.anchoredPosition = Vector2.zero;
            }

            if (interaction != null && interaction.contentRoot != null)
            {
                interaction.contentRoot.sizeDelta = new Vector2(mapConfig.mapUIWidth, mapConfig.mapUIHeight);
            }
        }

        private MapMarker Allocate(MapMarker prefab)
        {
            if (prefab == null)
            {
                Debug.LogError($"[MinimapManager] 分配失败: 物体 {name} 传入的 prefab 为空");
                return null;
            }

            if (!_pools.ContainsKey(prefab))
            {
                _pools[prefab] = new Stack<MapMarker>();
            }

            if (_pools[prefab].Count == 0)
            {
                return CreateNewMarkerToPool(prefab);
            }

            return _pools[prefab].Pop();
        }

        private MapMarker CreateNewMarkerToPool(MapMarker prefab)
        {
            if (prefab == null)
            {
                Debug.LogError($"[MinimapManager] 创建池对象失败: 物体 {name} 传入的 prefab 为空");
                return null;
            }

            if (markersContainer == null)
            {
                Debug.LogError($"[MinimapManager] 创建池对象失败: 物体 {name} 的 markersContainer 为空，prefab={prefab.name}");
                return null;
            }

            GameObject go = Instantiate(prefab.gameObject, markersContainer);
            MapMarker comp = go.GetComponent<MapMarker>();
            if (comp == null)
            {
                Debug.LogError($"[MinimapManager] 创建池对象失败: 预制体 {prefab.name} 缺失 MapMarker 组件");
                Destroy(go);
                return null;
            }

            comp.Initialize();
            comp.originPrefab = prefab;
            comp.Deactivate();

            if (!_pools.ContainsKey(prefab))
            {
                _pools[prefab] = new Stack<MapMarker>();
            }

            _pools[prefab].Push(comp);
            return comp;
        }

        private void ValidateReferences()
        {
            if (mapConfig == null)
            {
                Debug.LogError($"[MinimapManager] 引用检查失败: 物体 {name} 缺失 mapConfig");
            }

            if (markersContainer == null)
            {
                Debug.LogError($"[MinimapManager] 引用检查失败: 物体 {name} 缺失 markersContainer");
            }

            if (mapBackgroundImage == null)
            {
                Debug.LogError($"[MinimapManager] 引用检查失败: 物体 {name} 缺失 mapBackgroundImage");
            }
        }
    }
}