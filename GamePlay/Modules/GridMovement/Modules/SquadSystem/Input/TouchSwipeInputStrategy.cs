using UnityEngine;

namespace GridMovement.Modules.SquadSystem
{
    /// <summary>
    /// 触摸滑动输入（移动端）：按压并滑动后在抬起瞬间给出一个离散方向。
    /// </summary>
    public class TouchSwipeInputStrategy : MonoBehaviour, IInputStrategy
    {
        [SerializeField] private float minSwipeDistance = 40f; // 像素
        [SerializeField] private float maxSwipeTime = 0.6f;     // 秒

        private Vector2 startPos;
        private float startTime;
        private Vector2Int pendingDirection = Vector2Int.zero;
        private bool touching;

        public bool IsPressing { get; private set; }

        private void Update()
        {
            if (Input.touchCount == 0)
            {
                touching = false;
                IsPressing = false;
                return;
            }

            Touch t = Input.GetTouch(0);
            if (t.phase == TouchPhase.Began)
            {
                startPos = t.position;
                startTime = Time.time;
                touching = true;
                IsPressing = true;
            }
            else if (t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled)
            {
                float dt = Time.time - startTime;
                Vector2 delta = t.position - startPos;

                if (dt <= maxSwipeTime && delta.magnitude >= minSwipeDistance)
                {
                    // 离散成 4 向
                    if (Mathf.Abs(delta.x) >= Mathf.Abs(delta.y))
                    {
                        pendingDirection = delta.x > 0 ? Vector2Int.right : Vector2Int.left;
                    }
                    else
                    {
                        pendingDirection = delta.y > 0 ? Vector2Int.up : Vector2Int.down;
                    }
                }

                touching = false;
                IsPressing = false;
            }
            else
            {
                // 按压过程中，仅用于显示按压状态，不产生方向
                IsPressing = true;
            }
        }

        public Vector2Int ReadDirection()
        {
            // 一次性消费 pendingDirection
            Vector2Int dir = pendingDirection;
            pendingDirection = Vector2Int.zero;
            return dir;
        }
    }
}


