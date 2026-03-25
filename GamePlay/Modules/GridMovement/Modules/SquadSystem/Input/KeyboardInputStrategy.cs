using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 键盘输入（WASD / 方向键）
    /// </summary>
    public class KeyboardInputStrategy : MonoBehaviour, IInputStrategy
    {
        public bool IsPressing { get; private set; }

        public Vector2Int ReadDirection()
        {
            Vector2Int dir = Vector2Int.zero;

            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) dir = new Vector2Int(0, 1);
            else if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) dir = new Vector2Int(0, -1);
            else if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) dir = new Vector2Int(-1, 0);
            else if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) dir = new Vector2Int(1, 0);

            IsPressing = dir != Vector2Int.zero;
            return dir;
        }
    }
}


