using System;
using System.Collections.Generic;
using GamePlayArchitecture;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace LifeSurvivor
{
    /// <summary>
    /// 闪避开始/结束由原技能 Changed 通知；帧后段只采样角色姿态和淡出，不轮询输入或 UI。
    /// 残影固定在经过的位置，寿命读取本局战斗时间，暂停冻结，结束立即清空独立表现池。
    /// </summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(100)]
    public sealed class PlayerDodgeAfterimage : MonoBehaviour
    {
        [Tooltip("只引用角色身体与持枪层，不包含枪口、阴影和受击特效。")]
        [SerializeField]
        private SpriteRenderer[] characterSprites;
        [SerializeField]
        private SortingGroup sortingGroup;
        [SerializeField, Min(0.01f)]
        private float sampleSeconds = 0.035f;
        [SerializeField, Min(0.05f)]
        private float lifetimeSeconds = 0.22f;
        [SerializeField, Min(1)]
        private int capacity = 8;
        [SerializeField]
        private Color tint = new Color(0.78f, 0.88f, 0.82f, 0.46f);
        private ActorPool<ADodgeAfterimageActor> _pool;
        private Transform _root;
        private Transform _ground;
        private PlayerSkillRuntime _runtime;
        private readonly HashSet<ADodgeAfterimageActor> _active = new HashSet<ADodgeAfterimageActor>();
        private readonly List<ADodgeAfterimageActor> _step = new List<ADodgeAfterimageActor>();
        private bool _emitting;
        private double _nextSample;
        private Vector3 _lastPosition;

        public void BeginRun(PlayerSkillRuntime runtime, Transform ground)
        {
            EndRun();
            if (runtime == null || ground == null || sortingGroup == null || characterSprites == null ||
                characterSprites.Length == 0 || Array.Exists(characterSprites, sprite => sprite == null))
            {
                throw new InvalidOperationException("闪避残影需要本局技能、玩家位置、身体/持枪精灵与排序组。");
            }

            _runtime = runtime;
            _ground = ground;
            _root = new GameObject("Player Dodge Afterimages").transform;
            SceneManager.MoveGameObjectToScene(_root.gameObject, gameObject.scene);
            int slots = Mathf.Max(1, capacity);
            _pool = new ActorPool<ADodgeAfterimageActor>(slots, Create, slots);
        }

        private ADodgeAfterimageActor Create()
        {
            var instance = new GameObject("Dodge Snapshot");
            instance.SetActive(false);
            instance.transform.SetParent(_root, false);
            var actor = instance.AddComponent<ADodgeAfterimageActor>();
            actor.Build(characterSprites.Length);
            return actor;
        }

        public void SetDodging(bool active)
        {
            _emitting = active && isActiveAndEnabled && _runtime != null && _pool != null;
            if (_emitting && _runtime.Owner.World.CanFight)
            {
                Capture(_runtime.Owner.World.Time);
            }
        }

        private void Capture(double now)
        {
            _lastPosition = _ground.position;
            _nextSample = now + Mathf.Max(0.01f, sampleSeconds);
            var actor = _pool.Acquire(value => value.Initialize(this, characterSprites, sortingGroup,
                _lastPosition, now, Mathf.Max(0.05f, lifetimeSeconds), tint));
            if (actor != null)
            {
                _active.Add(actor);
            }
        }

        private void LateUpdate()
        {
            if (_runtime == null)
            {
                return;
            }

            if (!_runtime.Owner.IsAlive)
            {
                EndRun();
                return;
            }
            if (!_runtime.Owner.World.CanFight)
            {
                return;
            }

            double now = _runtime.Owner.World.Time;
            _step.Clear();
            _step.AddRange(_active);
            foreach (var actor in _step)
            {
                if (actor != null && !actor.IsRetiring)
                {
                    actor.Sample(now, sortingGroup.sortingOrder - 1);
                }
            }
            // 等身体/双臂完成本帧姿态后采样。卡顿不补排历史残影，撞墙不在原地堆叠。
            if (_emitting && now >= _nextSample && (_ground.position - _lastPosition).sqrMagnitude > 0.0025f)
            {
                Capture(now);
            }
        }

        internal void Forget(ADodgeAfterimageActor actor) => _active.Remove(actor);

        public void EndRun()
        {
            _emitting = false;
            _step.Clear();
            _step.AddRange(_active);
            foreach (var actor in _step)
            {
                if (actor != null && !actor.IsRetiring)
                {
                    actor.Despawn();
                }
            }

            _active.Clear();
            _step.Clear();
            _pool?.Dispose();
            _pool = null;
            if (_root != null)
            {
                Destroy(_root.gameObject);
            }

            _root = _ground = null;
            _runtime = null;
            _nextSample = 0;
            _lastPosition = Vector3.zero;
        }

        private void OnDisable() => EndRun();

        private void OnDestroy() => EndRun();
    }
}
