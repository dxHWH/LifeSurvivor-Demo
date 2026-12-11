using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using GamePlayArchitecture.Combat;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LifeSurvivor
{
    /// <summary>场景拥有的独立表现池。特效容量、随机外观与寿命均不参与伤害、刷怪、掉落或角色回收。</summary>
    [DisallowMultipleComponent]
    public sealed class CombatFeedbackSystem : MonoBehaviour, IAmmunitionPresentation
    {
        [SerializeField]
        private ACombatFeedbackActor effectPrefab;
        [SerializeField]
        private DamageScreenFeedback screen;
        [SerializeField]
        private Image settlementBackdrop;
        [SerializeField, Min(1)]
        private int hitCapacity = 64;
        [SerializeField, Min(1)]
        private int deathCapacity = 32;
        private ActorPool<ACombatFeedbackActor> _hits;
        private ActorPool<ACombatFeedbackActor> _deaths;
        private ActorPool<ACombatFeedbackActor> _playerDeath;
        [SerializeField, Min(1)]
        private int ammunitionCapacity = 96;
        private ActorPool<ACombatFeedbackActor> _ammunition;
        [Tooltip("非像素电弧外观；附着标记和连锁共用，数值不参与战斗结算。")]
        [SerializeField]
        private ElectricArcStyle electricStyle = new ElectricArcStyle();

        public ElectricArcStyle ElectricStyle => electricStyle ?? (electricStyle = new ElectricArcStyle());

        [Tooltip("非像素燃烧外观；与电弧共用原角色反馈生命周期，不修改燃烧 Buff 数值。")]
        [SerializeField]
        private BurningFlameStyle burningStyle = new BurningFlameStyle();

        public BurningFlameStyle BurningStyle => burningStyle ?? (burningStyle = new BurningFlameStyle());

        private readonly HashSet<ACombatFeedbackActor> _active = new HashSet<ACombatFeedbackActor>();
        private readonly List<ACombatFeedbackActor> _step = new List<ACombatFeedbackActor>();
        private Transform _root;
        private Transform _factory;
        private ACombatSessionBehaviour _session;
        private Guid _sessionId;
        private CharacterDamageFeedback _player;
        private CombatFeedbackSnapshot _pendingDeath;
        private bool _hasPlayerDeath;
        private bool _settlement;
        private double _playerHitAt = double.NegativeInfinity;
        private double _settlementAt;
        private Color _backdropColor;
        private bool _cachedBackdrop;

        public void BeginRun(ACombatSessionBehaviour session)
        {
            if (!_cachedBackdrop && settlementBackdrop != null)
            {
                _backdropColor = settlementBackdrop.color;
                _cachedBackdrop = true;
            }
            ReturnToMenu();
            DisposePools();
            if (effectPrefab == null || session == null || session.Runtime == null)
            {
                throw new InvalidOperationException("Assign combat feedback prefab and a started combat session.");
            }

            _session = session; // 会话身份在随后玩家初始化时从真实出生票据取得。
            _root = new GameObject("Combat Feedback Effects").transform;
            SceneManager.MoveGameObjectToScene(_root.gameObject, gameObject.scene);
            _factory = new GameObject("Inactive Factory").transform;
            _factory.SetParent(_root, false);
            _factory.gameObject.SetActive(false);
            _hits = new ActorPool<ACombatFeedbackActor>(4, Create, Mathf.Max(4, hitCapacity));
            _deaths = new ActorPool<ACombatFeedbackActor>(4, Create, Mathf.Max(4, deathCapacity));
            // 玩家死亡有单独保留槽，不受当帧怪物死亡特效尚未安全归还的影响。
            _playerDeath = new ActorPool<ACombatFeedbackActor>(1, Create, 1);
            _ammunition = new ActorPool<ACombatFeedbackActor>(4, Create, Mathf.Max(4, ammunitionCapacity));
        }

        private ACombatFeedbackActor Create()
        {
            var effect = Instantiate(effectPrefab, _factory, false);
            effect.gameObject.SetActive(false);
            effect.transform.SetParent(_root, false);
            return effect;
        }

        public void BindPlayer(CharacterDamageFeedback player, CombatIdentity birth)
        {
            _player = player;
            _sessionId = birth.Session;
        }

        private bool Accept(CombatFeedbackSnapshot snapshot) => isActiveAndEnabled && _session != null &&
            _session.CanFight && snapshot.Identity.Session == _sessionId;

        public void ShowHit(CombatFeedbackSnapshot snapshot, bool player)
        {
            if (!Accept(snapshot))
            {
                return;
            }

            if (player)
            {
                _playerHitAt = _session.Runtime.Time;
            }

            Spawn(_hits, snapshot, false, false, _session.Runtime.Time);
        }

        public void ShowDeath(CombatFeedbackSnapshot snapshot, bool player)
        {
            if (!Accept(snapshot))
            {
                return;
            }

            if (player)
            {
                if (_hasPlayerDeath)
                {
                    return;
                }

                _hasPlayerDeath = true;
                _pendingDeath = snapshot;
            }
            else
            {
                Spawn(_deaths, snapshot, true, false, _session.Runtime.Time);
            }
        }

        private void Spawn(ActorPool<ACombatFeedbackActor> pool, CombatFeedbackSnapshot snapshot, bool death, bool settlement, double now)
        {
            if (pool == null)
            {
                return;
            }
            // 池满直接略过显示；不能阻塞原伤害/掉落，不能借用敌人或弹体池的额度。
            var effect = pool.Acquire(value => value.Initialize(this, snapshot, death, settlement, now));
            if (effect != null)
            {
                _active.Add(effect);
            }
        }

        public void Forget(ACombatFeedbackActor effect) => _active.Remove(effect);

        public void ShowAmmunitionImpact(CombatIdentity source, Vector3 origin, Vector3 end, float radius, bool lightning)
        {
            if (_session == null || !_session.CanFight || source.Session != _sessionId || _ammunition == null)
            {
                return;
            }

            var snapshot = new CombatFeedbackSnapshot(source, origin, 1,
                            Mathf.Clamp(Mathf.RoundToInt(-origin.y * 100), -29000, 29000), 0, Array.Empty<FeedbackSprite>());
            var effect = _ammunition.Acquire(value => value.InitializeAmmunition(this, snapshot, end, radius, lightning, _session.Runtime.Time));
            if (effect != null)
            {
                _active.Add(effect);
            }
        }

        public void ShowLightningChain(CombatIdentity source, IReadOnlyList<LightningNode> path)
        {
            if (!isActiveAndEnabled || _session == null || !_session.CanFight || source.Session != _sessionId || _ammunition == null || path == null || path.Count == 0)
            {
                return;
            }

            foreach (var point in path)
            {
                if (point.Identity.Session != _sessionId)
                {
                    return;
                }
            }

            var origin = path[0].Position;
            var snapshot = new CombatFeedbackSnapshot(source, origin, 1,
                Mathf.Clamp(Mathf.RoundToInt(-origin.y * 100), -29000, 29000), 0, Array.Empty<FeedbackSprite>());
            // 整条链占一个原表现池槽；不按敌人数各建一份池，不用显示容量限制伤害对象。
            var effect = _ammunition.Acquire(value => value.InitializeLightning(this, snapshot, path, ElectricStyle, _session.Runtime.Time));
            if (effect != null)
            {
                _active.Add(effect);
            }
        }

        public void EndRun(bool defeated)
        {
            ClearEffects();
            _playerHitAt = double.NegativeInfinity;
            _settlement = defeated && _hasPlayerDeath && _pendingDeath.Identity.Session == _sessionId;
            _settlementAt = Time.unscaledTimeAsDouble;
            if (screen != null)
            {
                screen.SetFeedback(0, _settlement ? 1 : 0);
            }

            if (_settlement)
            {
                Spawn(_playerDeath, _pendingDeath, true, true, Time.unscaledTimeAsDouble);
            }

            UpdateBackdrop(_settlement ? 0 : 1);
            _hasPlayerDeath = false;
            _pendingDeath = default;
            _session = null;
        }

        public void ReturnToMenu()
        {
            ClearEffects();
            _hasPlayerDeath = _settlement = false;
            _pendingDeath = default;
            _playerHitAt = double.NegativeInfinity;
            _session = null;
            _sessionId = Guid.Empty;
            if (_player != null)
            {
                _player.RestoreForMenu();
            }

            if (screen != null)
            {
                screen.SetFeedback(0, 0);
            }

            UpdateBackdrop(1);
        }

        private void LateUpdate()
        {
            if (!_settlement && (_session == null || !_session.CanFight))
            {
                return;
            }

            double now = _settlement ? Time.unscaledTimeAsDouble : _session.Runtime.Time;
            _step.Clear();
            _step.AddRange(_active);
            foreach (var effect in _step)
            {
                if (effect != null && !effect.IsRetiring)
                {
                    effect.Sample((float)Math.Max(0, now - effect.BeganAt));
                }
            }

            if (!_settlement && screen != null)
            {
                screen.SetFeedback(1 - Mathf.Clamp01((float)((now - _playerHitAt) / 0.18)), 0);
            }

            if (_settlement)
            {
                UpdateBackdrop(Mathf.Clamp01((float)((now - _settlementAt) / 0.65)));
            }
        }

        private void UpdateBackdrop(float progress)
        {
            if (!_cachedBackdrop || settlementBackdrop == null)
            {
                return;
            }
            // 结算立即显示，短暂透出残影后恢复原遮罩；不修改按钮、输入、结算状态或战斗时间。
            Color color = _backdropColor;
            color.a *= Mathf.Lerp(0.45f, 1, progress);
            settlementBackdrop.color = color;
        }

        private void ClearEffects()
        {
            _step.Clear();
            _step.AddRange(_active);
            foreach (var effect in _step)
            {
                if (effect != null && !effect.IsRetiring)
                {
                    effect.Despawn();
                }
            }

            _active.Clear();
            _step.Clear();
        }

        private void DisposePools()
        {
            _hits?.Dispose();
            _deaths?.Dispose();
            _playerDeath?.Dispose();
            _ammunition?.Dispose();
            _ammunition = null;
            _hits = _deaths = _playerDeath = null;
            if (_root != null)
            {
                Destroy(_root.gameObject);
            }

            _root = _factory = null;
        }

        private void OnDisable() => ReturnToMenu();

        private void OnDestroy()
        {
            ReturnToMenu();
            DisposePools();
        }
    }
}
