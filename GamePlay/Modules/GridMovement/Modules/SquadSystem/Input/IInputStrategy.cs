using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 输入策略接口：用来抽象不同平台/设备的方向输入
    /// </summary>
    public interface IInputStrategy
    {
        /// <summary>
        /// 返回当前帧的方向输入（单位网格方向）。
        /// 只允许 8 向中的 4 向：上(0,1) 下(0,-1) 左(-1,0) 右(1,0)，或 (0,0)。
        /// </summary>
        Vector2Int ReadDirection();

        /// <summary>
        /// 是否处于按压/活跃状态（用于上层做长按节流）。
        /// 键盘：任一方向键被按下；
        /// 手柄：轴值超过死区；
        /// 触摸：当前有有效触控在滑动。
        /// </summary>
        bool IsPressing { get; }
    }
}


