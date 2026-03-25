using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 手柄输入（基于旧输入系统 Horizontal/Vertical 轴，或映射到同名轴）
    /// 通过死区与主轴优先规则，输出 4 向离散方向。
    /// </summary>
    public class GamepadInputStrategy : MonoBehaviour, IInputStrategy
    {
        [SerializeField] private string horizontalAxis = "Horizontal";
        [SerializeField] private string verticalAxis = "Vertical";
        [SerializeField, Range(0.05f, 0.9f)] private float deadzone = 0.4f;

        public bool IsPressing { get; private set; }

        public Vector2Int ReadDirection()
        {
            float x = Input.GetAxisRaw(horizontalAxis);
            float y = Input.GetAxisRaw(verticalAxis);

            Vector2 dir = new Vector2(x, y);
            if (dir.magnitude < deadzone)
            {
                IsPressing = false;
                return Vector2Int.zero;
            }

            // 主轴优先（避免斜向）：哪个绝对值更大就走哪个轴
            if (Mathf.Abs(x) >= Mathf.Abs(y))
            {
                int sx = x > 0 ? 1 : -1;
                IsPressing = true;
                return new Vector2Int(sx, 0);
            }
            else
            {
                int sy = y > 0 ? 1 : -1;
                IsPressing = true;
                return new Vector2Int(0, sy);
            }
        }
    }
}


