using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.Rendering;

namespace LifeSurvivor
{
    /// <summary>精灵快照不持有 Pawn/Transform；本体退休、换朝向或复用都不能修改死亡残影。</summary>
    public readonly struct FeedbackSprite
    {
        public readonly Sprite Sprite;
        public readonly Vector3 Position;
        public readonly Vector3 Scale;
        public readonly Quaternion Rotation;
        public readonly Color Color;
        public readonly bool FlipX;
        public readonly bool FlipY;
        public readonly int Order;

        public FeedbackSprite(SpriteRenderer renderer)
        {
            Sprite = renderer.sprite;
            Position = renderer.transform.position;
            Scale = renderer.transform.lossyScale;
            Rotation = renderer.transform.rotation;
            Color = renderer.color;
            FlipX = renderer.flipX;
            FlipY = renderer.flipY;
            Order = renderer.sortingOrder;
        }
    }
    public readonly struct CombatFeedbackSnapshot
    {
        public readonly CombatIdentity Identity;
        public readonly Vector3 Position;
        public readonly float Scale;
        public readonly int Order;
        public readonly int Layer;
        public readonly FeedbackSprite[] Sprites;

        public CombatFeedbackSnapshot(CombatIdentity identity, Vector3 position, float scale, int order, int layer, FeedbackSprite[] sprites)
        {
            Identity = identity;
            Position = position;
            Scale = scale;
            Order = order;
            Layer = layer;
            Sprites = sprites;
        }
    }

    /// <summary>
    /// 叠加材质闪白、状态染色和死亡可见性，不写 Sprite、姿态或移动输入。
    /// 所属 Actor 明确管理每次出生/关闭；CombatantBehaviour 只投递实际伤害与死亡结果。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterDamageFeedback : ActorComponent, ICombatDamagePresentation, ICombatEffectAnchor
    {
        protected override int InitializationOrder => -70;

        [SerializeField]
        private Transform visualRoot;
        [SerializeField]
        private SortingGroup sortingGroup;
        [Tooltip("只列角色整帧、身体和双臂；不包含阴影、枪口、喷流与 Boss 预警。")]
        [SerializeField]
        private SpriteRenderer[] characterSprites;
        [SerializeField]
        private bool player;
        [SerializeField, Min(0.01f)]
        private float flashSeconds = 0.08f;
        [SerializeField, Min(0)]
        private float feedbackGap = 0.1f;
        private static readonly int Flash = Shader.PropertyToID("_HitFlash");
        private MaterialPropertyBlock _block;
        private Renderer[] _renderers;
        private bool[] _originalForceOff;
        private CombatantBehaviour _source;
        private CombatFeedbackSystem _effects;
        private CombatIdentity _birth;
        private bool _bound;
        private bool _dead;
        private double _flashAt = double.NegativeInfinity;
        private double _lastHit = double.NegativeInfinity;
        private float _writtenFlash = -1;
        private AmmunitionStatusVisual _status;

        public Vector3 EffectAnchor => Capture(false).Position;

        private void Cache()
        {
            if (_renderers != null)
            {
                return;
            }

            if (visualRoot == null || characterSprites == null || characterSprites.Length == 0)
            {
                throw new InvalidOperationException("Assign damage feedback visual root and character sprites.");
            }

            _block = new MaterialPropertyBlock();
            _renderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            _originalForceOff = new bool[_renderers.Length];
            for (int i = 0; i < _renderers.Length; i++)
            {
                _originalForceOff[i] = _renderers[i].forceRenderingOff;
            }

            if (!player)
            {
                _status = new AmmunitionStatusVisual(visualRoot, characterSprites);
            }
        }

        protected override void OnActorStart(ActorComponentContext context)
        {
            var source = CombatActorContext.Require(context, Owner).Combat;
            Cache();
            RestoreForMenu();
            _source = source;
            _birth = source.Target.Identity;
            _bound = true;
            _effects = source.Session.GetComponent<CombatFeedbackSystem>();
            if (player && _effects != null)
            {
                _effects.BindPlayer(this, _birth);
            }

            _status?.Bind(source.Runtime.Buffs, _effects != null ? _effects.ElectricStyle : null,
                            _effects != null ? _effects.BurningStyle : null, _birth.Birth);
        }

        public void OnDamage(DamageResult result)
        {
            if (!_bound || _dead || !result.Applied || result.HealthLoss <= 0 || result.Killed || !result.Target.Equals(_birth) ||
                _source == null || _source.Session == null || !_source.Session.CanFight)
            {
                return;
            }

            double now = _source.Session.Runtime.Time;
            // 只合并显示，不合并伤害。密集命中保留短暂原色间隙，也不排队旧闪光。
            if (now - _lastHit < Mathf.Max(flashSeconds, feedbackGap))
            {
                return;
            }

            _lastHit = _flashAt = now;
            WriteFlash(1);
            if (_effects != null)
            {
                _effects.ShowHit(Capture(false), player);
            }
        }

        public void OnDeath(DamageResult result)
        {
            if (!_bound || _dead || !result.Applied || !result.Killed || !result.Target.Equals(_birth))
            {
                return;
            }

            _dead = true;
            WriteFlash(0);
            _status?.Unbind();
            var snapshot = Capture(player);
            // 隐藏仅用 forceRenderingOff；不禁用根对象，不让旧姿态复位把死者重新显示出来。
            SetHidden(true);
            if (_effects != null)
            {
                _effects.ShowDeath(snapshot, player);
            }
        }

        private CombatFeedbackSnapshot Capture(bool sprites)
        {
            Bounds bounds = new Bounds(visualRoot.position, Vector3.zero);
            bool found = false;
            List<FeedbackSprite> copies = sprites ? new List<FeedbackSprite>(characterSprites.Length) : null;
            foreach (var renderer in characterSprites)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.sprite == null || renderer.forceRenderingOff)
                {
                    continue;
                }

                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }

                copies?.Add(new FeedbackSprite(renderer));
            }
            int order = Mathf.Clamp(Mathf.RoundToInt(-visualRoot.position.y * 100), -29000, 29000);
            return new CombatFeedbackSnapshot(_birth, found ? bounds.center : visualRoot.position,
                Mathf.Clamp(Mathf.Abs(visualRoot.lossyScale.x), 0.2f, 3), order,
                sortingGroup != null ? sortingGroup.sortingLayerID : 0, copies?.ToArray() ?? Array.Empty<FeedbackSprite>());
        }

        private void LateUpdate()
        {
            if (!_bound || _dead || _source == null || _source.Session == null || !_source.Session.CanFight)
            {
                return;
            }

            if (!_source.Target.Identity.Equals(_birth))
            {
                EndFeedback();
                return;
            }
            _status?.Sample(_source.Session.Runtime.Time);
            float phase = Mathf.Clamp01((float)((_source.Session.Runtime.Time - _flashAt) / Mathf.Max(0.01f, flashSeconds)));
            WriteFlash(phase < 0.35f ? 1 : 1 - Mathf.InverseLerp(0.35f, 1, phase));
        }

        private void WriteFlash(float amount)
        {
            if (_block == null || Mathf.Approximately(_writtenFlash, amount))
            {
                return;
            }

            _writtenFlash = amount;
            foreach (var renderer in characterSprites)
            {
                if (renderer == null)
                {
                    continue;
                }

                renderer.GetPropertyBlock(_block);
                _block.SetFloat(Flash, amount);
                renderer.SetPropertyBlock(_block);
            }
        }

        private void SetHidden(bool hidden)
        {
            if (_renderers == null)
            {
                return;
            }

            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] != null)
                {
                    _renderers[i].forceRenderingOff = hidden || _originalForceOff[i];
                }
            }
        }

        private void EndFeedback()
        {
            _status?.Unbind();
            _bound = false;
            _source = null;
            _effects = null;
            _flashAt = _lastHit = double.NegativeInfinity;
            WriteFlash(0);
            // 场景玩家在死亡结算中仍存在，保持隐藏直到新局/菜单；池怪在停用后恢复默认显示权限。
            if (!_dead)
            {
                SetHidden(false);
            }
        }

        public void RestoreForMenu()
        {
            EndFeedback();
            _dead = false;
            SetHidden(false);
        }

        // 停止时保留玩家死亡隐藏，直到菜单/新局；池归还才恢复身体默认可见性。
        protected override void OnActorStop(ActorComponentStopReason reason) => EndFeedback();

        protected override void OnActorPoolRelease() => RestoreForMenu();

        protected override void OnActorDestroyed()
        {
            _status?.Dispose();
            _status = null;
        }
    }
}
