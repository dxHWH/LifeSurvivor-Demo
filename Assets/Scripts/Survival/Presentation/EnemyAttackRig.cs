using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 复用现有四向身体/双臂，按肩点组合显示姿态。仅由 CharacterVisual 调用，不自行 Update。
    /// 所有变换都在 Character Visual 子树内，不能移动根刚体、碰撞体或 Boss 预警条。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyAttackRig : MonoBehaviour
    {
        [SerializeField]
        private SpriteRenderer bodyDisplay;
        [SerializeField]
        private SpriteRenderer nearArmDisplay;
        [SerializeField]
        private SpriteRenderer farArmDisplay;
        [SerializeField]
        private MeshRenderer groundShadow;
        // 原制作脚本的整体旋转中心 (128,170)，按 PPU128、地面像素 (128,213) 换算。
        private static readonly Vector2 BodyPivot = new Vector2(0, 43f / 128);

        public bool Ready => bodyDisplay != null && nearArmDisplay != null && farArmDisplay != null && groundShadow != null;

        private bool _visible;

        public void Hide()
        {
            // 大部分怪处于移动状态；已隐藏时不重复写入所有 Transform。
            if (!_visible)
            {
                return;
            }

            if (bodyDisplay != null)
            {
                bodyDisplay.enabled = false;
                ResetPart(bodyDisplay.transform);
            }
            if (nearArmDisplay != null)
            {
                nearArmDisplay.enabled = false;
                ResetPart(nearArmDisplay.transform);
            }
            if (farArmDisplay != null)
            {
                farArmDisplay.enabled = false;
                ResetPart(farArmDisplay.transform);
            }
            if (groundShadow != null)
            {
                groundShadow.enabled = false;
                ResetPart(groundShadow.transform);
            }
            ResetPart(transform);
            _visible = false;
        }

        /// <summary>站定时沿原朝向呼吸。复用已有部件，不把零速度解释成朝下，也不冻结攻击末帧。</summary>
        public bool ShowIdle(EnemyAttackVisualDefinition definition, int facing, float phase, Color tint)
        {
            float breath = Mathf.Sin(phase);
            return Pose(definition, facing, Vector2.up * (0.00625f * breath), -breath,
                1 - 0.004f * breath, 1 + 0.008f * breath, 0, 0, 0, 0, tint,
                -2.3f * Mathf.Sin(phase + 0.5f), 2.7f * Mathf.Sin(phase + 1.3f));
        }

        /// <summary>从已经出手的姿态收招；没有会反向触发伤害的帧事件或回调。</summary>
        public bool ShowContact(EnemyAttackVisualDefinition definition, int facing, float progress, Color tint)
        {
            float reach = (1 - progress) * (1 - progress);
            Vector2 forward = Axis(facing);
            return Pose(definition, facing, forward * (definition.ContactReach * reach),
                -forward.x * definition.ContactLean * reach, 1 - 0.012f * reach, 1 + 0.008f * reach,
                reach, Mathf.Pow(1 - progress, 1.5f), definition.ArmReach * reach, definition.ArmStretch * reach, tint);
        }

        /// <summary>用同一四向部件表现蓄力、喷吐和收招；阶段由真实技能读取，不由本方法推进。</summary>
        public bool ShowSpit(EnemyAttackVisualDefinition definition, int facing, bool preparing, float progress, float emissionFraction, Color tint)
        {
            float fraction = Mathf.Clamp(emissionFraction, 0.01f, 1);
            float strength = preparing ? -0.6f * Mathf.Sin(progress * Mathf.PI * 0.5f) : progress < fraction ?
                0.3f + 0.7f * Mathf.Sin(progress / fraction * Mathf.PI) : 0.18f * Mathf.Pow(1 - Mathf.InverseLerp(fraction, 1, progress), 2);
            Vector2 forward = Axis(facing);
            float twitch = Mathf.Sin(progress * Mathf.PI * (preparing ? 2 : 6)) * 2;
            return Pose(definition, facing, forward * (6f / 128 * strength) + Vector2.up * (1.2f / 128 * strength),
                -forward.x * 3.2f * strength, 1 - 0.012f * strength, 1 + 0.010f * strength,
                0, 0, 0, 0, tint, -twitch, twitch * 1.6f);
        }

        /// <summary>口部随当前显示姿态变化，仍不改变根碰撞体或逻辑弹道。</summary>
        public Vector3 MouthPosition(Vector2 groundLocalMouth) => transform.TransformPoint(groundLocalMouth - BodyPivot);

        /// <summary>阶段进度直接来自 BossDash；接触命中只追加很小的身体反馈，不能抢占冲刺姿态。</summary>
        public bool ShowDash(EnemyAttackVisualDefinition definition, int facing, BossDash.Presentation state, double now, float impact, Color tint)
        {
            float progress = state.Progress(now);
            float ease = progress * progress * (3 - 2 * progress);
            Vector2 forward = state.Direction.sqrMagnitude > 0 ? state.Direction.normalized : Axis(facing);
            float lean;

            float brace;

            float squeeze;
            Vector2 offset;
            if (state.Phase == BossDash.DashPhase.Warning)
            {
                lean = -6 * ease;
                brace = -0.45f * ease;
                squeeze = -0.035f * ease;
                offset = -forward * (0.035f * ease) + Vector2.down * (0.015f * ease);
            }
            else
            {
                // 冲刺前倾抱臂；收招沿同一方向还原。这里的幅度均为美术参数，不是移动速度或距离。
                float strength = state.Phase == BossDash.DashPhase.Dash ? 1 : 1 - ease;
                lean = 19 * strength;
                brace = 0.6f * strength;
                squeeze = 0.02f * strength;
                offset = forward * (0.045f * strength);
            }
            offset -= forward * (0.018f * impact);
            return Pose(definition, facing, offset, -forward.x * lean, 1 - squeeze, 1 + squeeze,
                brace, brace * 0.85f, Mathf.Max(0, brace) * definition.ArmReach, 0, tint);
        }

        private bool Pose(EnemyAttackVisualDefinition definition, int facing, Vector2 offset, float lean,
            float width, float height, float nearStrike, float farStrike, float reach, float stretch, Color tint,
            float nearSway = 0, float farSway = 0)
        {
            var parts = definition.Facing(facing);
            if (!Ready || parts == null || !parts.IsComplete)
            {
                return false;
            }

            _visible = true;
            transform.localPosition = BodyPivot + offset;
            transform.localRotation = Quaternion.Euler(0, 0, lean);
            transform.localScale = new Vector3(width, height, 1);
            bodyDisplay.sprite = parts.Body;
            bodyDisplay.color = tint;
            bodyDisplay.enabled = true;
            bodyDisplay.transform.localPosition = -BodyPivot;
            bodyDisplay.transform.localRotation = Quaternion.identity;
            bodyDisplay.transform.localScale = Vector3.one;
            // 正面双臂在身体前，背面在身体后，侧面一前一后；SortingGroup 让整只怪一起按地面排序。
            bodyDisplay.sortingOrder = facing == 1 ? 2 : facing == 2 ? 0 : 1;
            nearArmDisplay.sortingOrder = facing == 1 ? 1 : 2;
            farArmDisplay.sortingOrder = facing == 2 ? 1 : 0;
            Vector2 forward = Axis(facing);
            Vector3 scale = new Vector3(1 + Mathf.Abs(forward.x) * stretch, 1 + Mathf.Abs(forward.y) * stretch, 1);
            Arm(nearArmDisplay, parts.NearArm, parts.NearShoulder, parts.NearRestAngle + parts.NearStrikeAngle * nearStrike + nearSway,
                forward * reach, scale, tint);
            Arm(farArmDisplay, parts.FarArm, parts.FarShoulder, parts.FarRestAngle + parts.FarStrikeAngle * farStrike + farSway,
                forward * (reach * 0.65f), scale, tint);
            // 阴影是已有固定网格，留在地面，不跟随身体倾斜或收缩。
            groundShadow.enabled = true;
            groundShadow.sortingOrder = -1;
            groundShadow.transform.localScale = new Vector3(definition.ShadowScale.x, definition.ShadowScale.y, 1);
            return true;
        }

        private static void Arm(SpriteRenderer renderer, Sprite sprite, Vector2 shoulder, float degrees, Vector2 offset, Vector3 scale, Color tint)
        {
            Quaternion rotation = Quaternion.Euler(0, 0, degrees);
            renderer.sprite = sprite;
            renderer.color = tint;
            renderer.enabled = true;
            // Sprite 自身仍用地面 Pivot；补偿旋转/缩放，让肩点留在身体上的原位置。
            renderer.transform.localPosition = (Vector3)(shoulder - BodyPivot + offset) - rotation * Vector3.Scale(shoulder, scale);
            renderer.transform.localRotation = rotation;
            renderer.transform.localScale = scale;
        }

        private static void ResetPart(Transform part)
        {
            part.localPosition = Vector3.zero;
            part.localRotation = Quaternion.identity;
            part.localScale = Vector3.one;
        }

        private static Vector2 Axis(int direction)
        {
            switch (direction)
            {
                case 1:
                    return Vector2.up;
                case 3:
                    return Vector2.left;
                case 4:
                    return Vector2.right;
                default:
                    return Vector2.down;
            }
        }
    }
}
