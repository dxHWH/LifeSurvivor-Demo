using GamePlayArchitecture;
using UnityEngine;
using UnityEngine.Rendering;

namespace LifeSurvivor
{
    /// <summary>独立表现池中的静态角色残影；只保存精灵快照，不复制角色、武器或碰撞组件。</summary>
    public sealed class ADodgeAfterimageActor : AActor
    {
        private PlayerDodgeAfterimage _owner;
        private SortingGroup _sorting;
        private SpriteRenderer[] _renderers;
        private FeedbackSprite[] _snapshots;
        private double _started;
        private float _duration;
        private Color _tint;
        private int _order;

        /// <summary>工厂在非激活对象上创建显示层，每个池实例只分配一次。</summary>
        internal void Build(int layers)
        {
            _sorting = gameObject.AddComponent<SortingGroup>();
            _renderers = new SpriteRenderer[layers];
            _snapshots = new FeedbackSprite[layers];
            for (int i = 0; i < layers; i++)
            {
                var layer = new GameObject("Snapshot Layer " + i);
                layer.transform.SetParent(transform, false);
                _renderers[i] = layer.AddComponent<SpriteRenderer>();
                _renderers[i].enabled = false;
            }
        }

        internal void Initialize(PlayerDodgeAfterimage owner, SpriteRenderer[] sources, SortingGroup sorting,
            Vector3 position, double now, float duration, Color tint)
        {
            _owner = owner;
            _started = now;
            _duration = duration;
            _tint = tint;
            transform.SetPositionAndRotation(position, Quaternion.identity);
            transform.localScale = Vector3.one;
            _sorting.sortingLayerID = sorting.sortingLayerID;
            _order = sorting.sortingOrder - 1;
            _sorting.sortingOrder = _order;
            for (int i = 0; i < _renderers.Length; i++)
            {
                var source = sources[i];
                var display = _renderers[i];
                bool visible = source != null && source.enabled && source.gameObject.activeInHierarchy &&
                    !source.forceRenderingOff && source.sprite != null;
                display.enabled = visible;
                if (!visible)
                {
                    display.sprite = null;
                    _snapshots[i] = default;
                    continue;
                }
                var snapshot = new FeedbackSprite(source);
                _snapshots[i] = snapshot;
                display.sprite = snapshot.Sprite;
                display.flipX = snapshot.FlipX;
                display.flipY = snapshot.FlipY;
                display.transform.SetPositionAndRotation(snapshot.Position, snapshot.Rotation);
                display.transform.localScale = snapshot.Scale;
                display.sortingOrder = snapshot.Order;
                display.sortingLayerID = source.sortingLayerID;
                // 共用已引用的精灵材质，不复制本体的受击闪白属性块，也不生成临时材质。
                display.sharedMaterial = source.sharedMaterial;
            }
            Sample(now, _order);
        }

        internal void Sample(double now, int playerOrder)
        {
            if (IsRetiring)
            {
                return;
            }

            float progress = Mathf.Clamp01((float)((now - _started) / _duration));
            if (progress >= 1)
            {
                Despawn();
                return;
            }
            // 向上闪避时，先前较低位置的残影也不能盖到当前角色前面。
            _sorting.sortingOrder = Mathf.Min(_order, playerOrder);
            float fade = 1 - progress;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (!_renderers[i].enabled)
                {
                    continue;
                }

                Color color = _snapshots[i].Color * _tint;
                color.a *= fade * fade;
                _renderers[i].color = color;
            }
        }

        private void Hide()
        {
            if (_renderers == null)
            {
                return;
            }

            for (int i = 0; i < _renderers.Length; i++)
            {
                _renderers[i].enabled = false;
                _renderers[i].sprite = null;
                _snapshots[i] = default;
            }
        }

        protected override void OnPoolAcquire()
        {
            base.OnPoolAcquire();
            EnabledTickPhases = TickPhases.None;
            _owner = null;
            Hide();
        }

        protected override void OnRetire()
        {
            Hide();
            _owner?.Forget(this);
            _owner = null;
            base.OnRetire();
        }

        protected override void OnPoolRelease()
        {
            Hide();
            _started = 0;
            _owner = null;
            base.OnPoolRelease();
        }
    }
}
