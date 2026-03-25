using System.Runtime.CompilerServices;
using UnityEngine;

namespace Minimap.Core
{
    /// <summary>
    /// 坐标映射器
    /// 职责：
    /// 1. 负责把 3D 世界坐标映射到 2D 小地图局部坐标
    /// 2. 负责边界检测与边缘吸附
    /// 设计意图：
    /// - 我将这里保持为纯数学工具层，不引入场景状态与运行时依赖
    /// - 我在入口处做配置保护，防止配置异常直接把整个小地图系统映射成脏数据
    /// </summary>
    public static class CoordinateMapper
    {
        /// <summary>
        /// 世界坐标转换为小地图局部坐标
        /// 我约定返回值基于地图中心点，适配 ContentRoot 的 Pivot 为 0.5,0.5 的标准结构
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 WorldToMapPosition(Vector3 worldPos, MapConfig config)
        {
            if (config == null)
            {
                Debug.LogError($"[CoordinateMapper] 映射失败: config 为空，worldPos={worldPos}");
                return Vector2.zero;
            }

            if (Mathf.Abs(config.RangeX) <= 0.0001f || Mathf.Abs(config.RangeZ) <= 0.0001f)
            {
                Debug.LogError(
                    $"[CoordinateMapper] 映射失败: 地图范围非法，RangeX={config.RangeX}, RangeZ={config.RangeZ}, worldPos={worldPos}, config={config.name}");
                return Vector2.zero;
            }

            float normX = (worldPos.x - config.minX) / config.RangeX;
            float normZ = (worldPos.z - config.minZ) / config.RangeZ;

            if (config.flipHorizontal)
            {
                normX = 1f - normX;
            }

            if (config.flipVertical)
            {
                normZ = 1f - normZ;
            }

            float mapX = (normX - 0.5f) * config.mapUIWidth;
            float mapY = (normZ - 0.5f) * config.mapUIHeight;
            return new Vector2(mapX, mapY);
        }

        /// <summary>
        /// 检查世界坐标是否处于地图配置范围内
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsInBounds(Vector3 worldPos, MapConfig config)
        {
            if (config == null)
            {
                Debug.LogError($"[CoordinateMapper] 边界检测失败: config 为空，worldPos={worldPos}");
                return false;
            }

            return worldPos.x >= config.minX &&
                   worldPos.x <= config.maxX &&
                   worldPos.z >= config.minZ &&
                   worldPos.z <= config.maxZ;
        }

        /// <summary>
        /// 将 UI 坐标限制在地图边界内
        /// 支持矩形地图与圆形地图两种吸附方式
        /// </summary>
        public static Vector2 ClampToBorder(Vector2 mapPos, MapConfig config, float padding = 15f)
        {
            if (config == null)
            {
                Debug.LogError($"[CoordinateMapper] 边缘吸附失败: config 为空，mapPos={mapPos}, padding={padding}");
                return mapPos;
            }

            if (config.mapUIWidth <= 0f || config.mapUIHeight <= 0f)
            {
                Debug.LogError(
                    $"[CoordinateMapper] 边缘吸附失败: 地图UI尺寸非法，mapUIWidth={config.mapUIWidth}, mapUIHeight={config.mapUIHeight}, config={config.name}");
                return mapPos;
            }

            if (config.shape == MapConfig.MapShape.Circle)
            {
                float maxRadius = (config.mapUIWidth * 0.5f) - padding;
                if (maxRadius < 0f)
                {
                    Debug.LogError(
                        $"[CoordinateMapper] 圆形吸附失败: 计算出的最大半径非法，maxRadius={maxRadius}, padding={padding}, config={config.name}");
                    return Vector2.zero;
                }

                return Vector2.ClampMagnitude(mapPos, maxRadius);
            }

            float halfW = (config.mapUIWidth * 0.5f) - padding;
            float halfH = (config.mapUIHeight * 0.5f) - padding;

            if (halfW < 0f || halfH < 0f)
            {
                Debug.LogError(
                    $"[CoordinateMapper] 矩形吸附失败: 计算出的半尺寸非法，halfW={halfW}, halfH={halfH}, padding={padding}, config={config.name}");
                return Vector2.zero;
            }

            float x = Mathf.Clamp(mapPos.x, -halfW, halfW);
            float y = Mathf.Clamp(mapPos.y, -halfH, halfH);
            return new Vector2(x, y);
        }
    }
}