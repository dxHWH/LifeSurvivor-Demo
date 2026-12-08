using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 只读实际刚体速度选择待机/四向移动，按战斗时间播放现成帧；没有攻击事件或伤害逻辑。
    /// 图形位于独立子物体，地面 Pivot 排序不会改变根物理形状或控制关系。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterVisual : MonoBehaviour
    {
        [SerializeField] private CharacterAnimationSet animations;
        [SerializeField] private SpriteRenderer display;
        [SerializeField] private Color tint = Color.white;
        private Rigidbody2D _body;
        private CombatantBehaviour _combat;
        private AActor _actor;
        private int _direction;
        private double _started;

        private void OnEnable() => ResetAnimation();
        /// <summary>每次池激活及游戏内重新开局都回到初帧，不沿用上次租用的动画时刻。</summary>
        public void ResetAnimation()
        {
            _body = GetComponent<Rigidbody2D>(); _combat = GetComponent<CombatantBehaviour>(); _actor = GetComponent<AActor>();
            _direction = 0; _started = _combat != null && _combat.Session != null ? _combat.Session.Runtime.Time : 0;
            ApplyFrame(0);
        }
        private void LateUpdate()
        {
            if (display == null || animations == null) return;
            display.sortingOrder = Mathf.Clamp(Mathf.RoundToInt(-display.transform.position.y * 100), -29000, 29000);
            if (_combat == null || !_combat.Target.IsAlive || _combat.Session == null || !_combat.Session.CanFight || _actor.IsRetiring) return;
            Vector2 velocity = _body.velocity;
            int direction = velocity.sqrMagnitude < 0.0004f ? 0 : Mathf.Abs(velocity.x) > Mathf.Abs(velocity.y)
                ? (velocity.x < 0 ? 3 : 4) : velocity.y < 0 ? 2 : 1;
            double now = _combat.Session.Runtime.Time;
            if (direction != _direction) { _direction = direction; _started = now; }
            ApplyFrame((int)((now - _started) * animations.FramesPerSecond));
        }
        private void ApplyFrame(int frame)
        {
            if (animations == null || display == null) return;
            var frames = animations.Frames(_direction);
            if (frames == null || frames.Length == 0) return;
            display.sprite = frames[Mathf.Max(0, frame) % frames.Length]; display.color = tint;
        }
    }
}
