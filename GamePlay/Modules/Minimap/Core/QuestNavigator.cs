using Minimap.Core;
using Minimap.Markers;
using StellarFramework;
using UnityEngine;

namespace Minimap.Extras
{
    /// <summary>
    /// 任务导航控制器
    /// 职责：
    /// 1. 在指定世界坐标创建任务图标
    /// 2. 接收任意世界路径点数组绘制任务路线
    /// 3. 管理任务导航临时目标对象的生命周期
    /// 设计意图：
    /// - 我把“任务目标点”和“任务路径线”统一收口到这里，避免业务层同时直接操作 Marker 和 RouteManager
    /// - 我显式管理临时目标物体，避免重复切任务时产生悬挂引用和脏数据
    /// </summary>
    [DisallowMultipleComponent]
    public class QuestNavigator : MonoBehaviour
    {
        [Header("图标样式")] [Tooltip("任务专用的 Marker 预制体。不填时回退到 MinimapManager 的默认 Marker")]
        public MapMarker questMarkerPrefab;

        public Sprite questIcon;
        public Color questColor = Color.yellow;

        [Tooltip("任务图标超出地图范围时，是否吸附到边缘作为方向指示")] public bool clampToBorder = true;

        [Header("模块引用")] [Tooltip("必须引用场景中的 RouteManager，用于绘制导航线")]
        public MinimapRouteManager routeManager;

        private MapMarker _currentQuestMarker;
        private GameObject _tempTargetObj;
        private string _tempTargetName = "Quest_Marker_Ref";

        /// <summary>
        /// 仅设置任务图标，不绘制路径
        /// 适用于只需要标出目标位置，不需要展示详细路径的任务
        /// </summary>
        public void SetQuestMarker(Vector3 worldPosition)
        {
            if (!EnsureManagerReady())
            {
                Debug.LogError(
                    $"[QuestNavigator] 设置任务点失败: 物体 {name} 检测到 MinimapManager 未就绪，worldPosition={worldPosition}");
                return;
            }

            CreateOrUpdateMarker(worldPosition);
            ClearRouteOnly();

            Debug.Log($"[QuestNavigator] 任务点已设定，position={worldPosition}");
        }

        /// <summary>
        /// 设置任务路径，任务图标自动落在路径最后一个点
        /// 适用于服务器下发路径、配置表路径、寻路结果路径等常规导航需求
        /// </summary>
        public void SetQuestPath(Vector3[] pathPoints)
        {
            if (!EnsureManagerReady())
            {
                Debug.LogError($"[QuestNavigator] 设置任务路径失败: 物体 {name} 检测到 MinimapManager 未就绪");
                return;
            }

            if (pathPoints == null || pathPoints.Length == 0)
            {
                Debug.LogError($"[QuestNavigator] 设置任务路径失败: 物体 {name} 传入的 pathPoints 为空");
                return;
            }

            Vector3 endPoint = pathPoints[pathPoints.Length - 1];
            CreateOrUpdateMarker(endPoint);
            DrawRouteInternal(pathPoints);

            Debug.Log($"[QuestNavigator] 任务路径已设定，节点数={pathPoints.Length}，终点={endPoint}");
        }

        /// <summary>
        /// 显式设置任务图标位置和路径
        /// 适用于路径终点和真实任务点不重合的场景，例如路径只导向门口，任务点位于屋内
        /// </summary>
        public void SetQuestPath(Vector3 targetPos, Vector3[] pathPoints)
        {
            if (!EnsureManagerReady())
            {
                Debug.LogError($"[QuestNavigator] 设置任务路径失败: 物体 {name} 检测到 MinimapManager 未就绪，targetPos={targetPos}");
                return;
            }

            CreateOrUpdateMarker(targetPos);

            if (pathPoints == null || pathPoints.Length == 0)
            {
                ClearRouteOnly();
                Debug.Log($"[QuestNavigator] 仅更新了任务点，未提供路径，targetPos={targetPos}");
                return;
            }

            DrawRouteInternal(pathPoints);
            Debug.Log($"[QuestNavigator] 任务路径已设定，节点数={pathPoints.Length}，目标点={targetPos}");
        }

        /// <summary>
        /// 清理当前任务导航
        /// 我会同时清理图标、临时目标对象和路线，避免下一次任务复用旧状态
        /// </summary>
        public void ClearQuest()
        {
            RemoveQuestMarker();
            DestroyTempTarget();
            ClearRouteOnly();
            Debug.Log($"[QuestNavigator] 任务导航已清理，object={name}");
        }

        private void CreateOrUpdateMarker(Vector3 pos)
        {
            MinimapManager manager = MinimapManager.Instance;
            if (manager == null)
            {
                Debug.LogError($"[QuestNavigator] 创建任务图标失败: 物体 {name} 检测到 MinimapManager 为空，targetPos={pos}");
                return;
            }

            EnsureTempTarget();
            if (_tempTargetObj == null)
            {
                Debug.LogError($"[QuestNavigator] 创建任务图标失败: 物体 {name} 无法创建临时目标对象，targetPos={pos}");
                return;
            }

            _tempTargetObj.transform.position = pos;

            if (_currentQuestMarker != null)
            {
                return;
            }

            _currentQuestMarker = manager.Register(
                target: _tempTargetObj.transform,
                prefabOverride: questMarkerPrefab,
                icon: questIcon,
                color: questColor,
                syncRotation: false,
                clampToBorder: clampToBorder,
                hideOutOfBounds: false,
                rotationOffset: 0f
            );

            if (_currentQuestMarker == null)
            {
                Debug.LogError(
                    $"[QuestNavigator] 创建任务图标失败: 物体 {name} 注册 Marker 返回空，questMarkerPrefab={questMarkerPrefab}, questIcon={questIcon}, questColor={questColor}");
            }
        }

        private void DrawRouteInternal(Vector3[] pathPoints)
        {
            if (pathPoints == null || pathPoints.Length == 0)
            {
                Debug.LogError($"[QuestNavigator] 绘制路径失败: 物体 {name} 传入的 pathPoints 为空");
                return;
            }

            if (routeManager == null)
            {
                Debug.LogError($"[QuestNavigator] 绘制路径失败: 物体 {name} 缺失 routeManager 引用，pathCount={pathPoints.Length}");
                return;
            }

            routeManager.DrawRoute(pathPoints);
        }

        private void ClearRouteOnly()
        {
            if (routeManager == null)
            {
                return;
            }

            routeManager.ClearRoute();
        }

        private void RemoveQuestMarker()
        {
            if (_currentQuestMarker == null)
            {
                return;
            }

            MinimapManager manager = MinimapManager.Instance;
            if (manager == null)
            {
                Debug.LogError(
                    $"[QuestNavigator] 移除任务图标失败: 物体 {name} 检测到 MinimapManager 为空，marker={_currentQuestMarker.name}");
                _currentQuestMarker = null;
                return;
            }

            manager.RemoveMarker(_currentQuestMarker);
            _currentQuestMarker = null;
        }

        private void EnsureTempTarget()
        {
            if (_tempTargetObj != null)
            {
                return;
            }

            _tempTargetObj = new GameObject(_tempTargetName);
            if (_tempTargetObj == null)
            {
                Debug.LogError($"[QuestNavigator] 创建临时目标失败: 物体 {name} 创建 GameObject 返回空");
                return;
            }

            _tempTargetObj.hideFlags = HideFlags.DontSave;
        }

        private void DestroyTempTarget()
        {
            if (_tempTargetObj == null)
            {
                return;
            }

            Destroy(_tempTargetObj);
            _tempTargetObj = null;
        }

        private bool EnsureManagerReady()
        {
            if (MinimapManager.Instance == null)
            {
                return false;
            }

            if (MinimapManager.Instance.mapConfig == null)
            {
                Debug.LogError($"[QuestNavigator] 检查失败: 物体 {name} 检测到 MinimapManager.mapConfig 为空");
                return false;
            }

            return true;
        }

        private void OnDestroy()
        {
            RemoveQuestMarker();
            DestroyTempTarget();
        }
    }
}