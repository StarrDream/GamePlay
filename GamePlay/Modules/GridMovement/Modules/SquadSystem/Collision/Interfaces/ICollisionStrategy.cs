using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 碰撞检测策略接口 - 用于检测网格移动是否可行
    /// </summary>
    public interface ICollisionStrategy
    {
        /// <summary>
        /// 检测是否可以移动到目标位置
        /// </summary>
        /// <param name="currentPosition">当前世界坐标</param>
        /// <param name="direction">移动方向（网格坐标）</param>
        /// <param name="gridSize">网格大小</param>
        /// <returns>true = 可通行, false = 有障碍</returns>
        bool CanMove(Vector3 currentPosition, Vector2Int direction, float gridSize);

        /// <summary>
        /// 获取最后一次检测碰撞的物体（可选）
        /// </summary>
        Collider GetLastHitCollider();
    }
}


