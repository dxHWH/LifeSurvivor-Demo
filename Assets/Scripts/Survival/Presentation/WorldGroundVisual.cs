using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 纯背景显示：用世界网格对齐的平铺地面覆盖镜头，复用固定数量的地面装饰 Renderer。
    /// 不创建 Actor、碰撞体或计时器，不使用玩法随机数；镜头移动和游戏内重开不会改变同一位置的图案。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WorldGroundVisual : MonoBehaviour
    {
        [SerializeField, Tooltip("正式场景绑定 Main Camera；背景读取跟随结束后的最终镜头范围。")]
        private Camera viewCamera;
        [SerializeField]
        private SpriteRenderer ground;
        [SerializeField, Min(0)]
        private float groundPadding = 2;
        [SerializeField, Tooltip("预先保存在 Prefab 中的显示槽位，移动时复用，不追加生成对象。")]
        private SpriteRenderer[] detailSlots;
        [SerializeField]
        private Sprite[] detailSprites;
        [SerializeField, Min(1)]
        private float detailSpacing = 6;
        [SerializeField]
        private int decorationSeed = 241209;
        private int _minX;
        private int _maxX;
        private int _minY;
        private int _maxY;
        private bool _layoutDirty = true;

        private void OnEnable()
        {
            _layoutDirty = true;
            // 本项目使用 Built-in 渲染管线；相机剔除前刷新，避免与 World.LateTick 的镜头跟随顺序竞争。
            Camera.onPreCull += BeforeCull;
            Refresh();
        }

        private void OnDisable() => Camera.onPreCull -= BeforeCull;

        private void OnValidate() => _layoutDirty = true;

        private void BeforeCull(Camera camera)
        {
            if (camera == viewCamera)
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            if (viewCamera == null || ground == null || ground.sprite == null || !viewCamera.orthographic)
            {
                return;
            }

            float forwardZ = viewCamera.transform.forward.z;
            if (Mathf.Abs(forwardZ) < 0.9999f)
            {
                return; // 与现有玩法相同：正对 XY，允许绕 Z 旋转。
            }

            float depth = (ground.transform.position.z - viewCamera.transform.position.z) / forwardZ;
            if (depth <= viewCamera.nearClipPlane || depth >= viewCamera.farClipPlane)
            {
                return;
            }

            Vector2 a = viewCamera.ViewportToWorldPoint(new Vector3(0, 0, depth));
            Vector2 b = viewCamera.ViewportToWorldPoint(new Vector3(1, 0, depth));
            Vector2 c = viewCamera.ViewportToWorldPoint(new Vector3(0, 1, depth));
            Vector2 d = viewCamera.ViewportToWorldPoint(new Vector3(1, 1, depth));
            Vector2 min = Vector2.Min(Vector2.Min(a, b), Vector2.Min(c, d));
            Vector2 max = Vector2.Max(Vector2.Max(a, b), Vector2.Max(c, d));
            FitGround(min, max);
            PlaceDetails(min, max);
        }

        private void FitGround(Vector2 min, Vector2 max)
        {
            Vector2 scale = ground.transform.lossyScale;
            if (scale.x <= 0 || scale.y <= 0)
            {
                return;
            }

            Vector2 tile = ground.sprite.rect.size / ground.sprite.pixelsPerUnit;
            Vector2 worldTile = Vector2.Scale(tile, scale);
            if (worldTile.x <= 0 || worldTile.y <= 0)
            {
                return;
            }

            float padding = Mathf.Max(0, groundPadding);
            int left = Mathf.FloorToInt((min.x - padding) / worldTile.x);
            int right = Mathf.CeilToInt((max.x + padding) / worldTile.x);
            int bottom = Mathf.FloorToInt((min.y - padding) / worldTile.y);
            int top = Mathf.CeilToInt((max.y + padding) / worldTile.y);
            Vector2 size = new Vector2((right - left) * tile.x, (top - bottom) * tile.y);
            Vector3 center = new Vector3((left + right) * worldTile.x * 0.5f,
                (bottom + top) * worldTile.y * 0.5f, ground.transform.position.z);
            // 左下角始终在世界原点的整数格上；移动或改变窗口大小时，纹理仍落在同一世界位置。
            ground.drawMode = SpriteDrawMode.Tiled;
            ground.tileMode = SpriteTileMode.Continuous;
            if (ground.size != size)
            {
                ground.size = size;
            }

            if (ground.transform.position != center)
            {
                ground.transform.position = center;
            }

            ground.sortingOrder = -32000;
        }

        private void PlaceDetails(Vector2 min, Vector2 max)
        {
            if (detailSlots == null || detailSlots.Length == 0)
            {
                return;
            }

            if (detailSprites == null || detailSprites.Length == 0)
            {
                foreach (var slot in detailSlots)
                {
                    if (slot != null)
                    {
                        slot.enabled = false;
                    }
                }

                return;
            }
            float spacing = Mathf.Max(1, detailSpacing);
            // 装饰有透明画布与地面 Pivot，提前覆盖屏外三单位，跨格时在画外换槽位。
            int left = Mathf.FloorToInt((min.x - 3) / spacing);

            int right = Mathf.FloorToInt((max.x + 3) / spacing);
            int bottom = Mathf.FloorToInt((min.y - 3) / spacing);

            int top = Mathf.FloorToInt((max.y + 3) / spacing);
            if (!_layoutDirty && left == _minX && right == _maxX && bottom == _minY && top == _maxY)
            {
                return;
            }

            _layoutDirty = false;
            _minX = left;
            _maxX = right;
            _minY = bottom;
            _maxY = top;
            int centerX = Mathf.FloorToInt((min.x + max.x) * 0.5f / spacing);
            int centerY = Mathf.FloorToInt((min.y + max.y) * 0.5f / spacing);
            int radius = Mathf.Max(Mathf.Max(centerX - left, right - centerX), Mathf.Max(centerY - bottom, top - centerY));
            int used = 0;
            // 从中心向外使用有限槽位。极宽画面优先保留可见中心的细节，地面覆盖不受槽位数量限制。
            PutDetail(centerX, centerY, spacing, ref used);
            for (int ring = 1; ring <= radius && used < detailSlots.Length; ring++)
            {
                for (int x = centerX - ring; x <= centerX + ring && used < detailSlots.Length; x++)
                {
                    PutDetail(x, centerY - ring, spacing, ref used);
                    PutDetail(x, centerY + ring, spacing, ref used);
                }
                for (int y = centerY - ring + 1; y < centerY + ring && used < detailSlots.Length; y++)
                {
                    PutDetail(centerX - ring, y, spacing, ref used);
                    PutDetail(centerX + ring, y, spacing, ref used);
                }
            }
            for (int i = used; i < detailSlots.Length; i++)
            {
                if (detailSlots[i] != null)
                {
                    detailSlots[i].enabled = false;
                }
            }
        }

        private void PutDetail(int x, int y, float spacing, ref int used)
        {
            if (used >= detailSlots.Length || x < _minX || x > _maxX || y < _minY || y > _maxY)
            {
                return;
            }

            var slot = detailSlots[used++];
            if (slot == null)
            {
                return;
            }

            uint hash = CellHash(x, y);
            slot.sprite = detailSprites[(hash >> 24) % (uint)detailSprites.Length];
            slot.enabled = slot.sprite != null;
            float offsetX = (hash & 1023) / 1023f;

            float offsetY = ((hash >> 10) & 1023) / 1023f;
            // 偏移留在格子内部，图案由格子坐标确定；不随时间、玩家出生或全局 Random 改变。
            slot.transform.position = new Vector3((x + 0.25f + offsetX * 0.5f) * spacing,
                (y + 0.25f + offsetY * 0.5f) * spacing, ground.transform.position.z);
            float size = 0.85f + ((hash >> 20) & 15) / 15f * 0.3f;
            slot.transform.localScale = new Vector3(size, size, 1);
            slot.transform.rotation = Quaternion.Euler(0, 0, (((hash >> 16) & 15) - 7.5f) * 1.5f);
            slot.flipX = (hash & 0x80000000) != 0;
            slot.sortingOrder = -31990; // 地面装饰始终低于 Boss 预警、角色、弹体与拾取物。
        }

        private uint CellHash(int x, int y)
        {
            unchecked
            {
                uint value = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ (uint)decorationSeed;
                value ^= value >> 16;
                value *= 0x7feb352du;
                value ^= value >> 15;
                value *= 0x846ca68bu;
                return value ^ (value >> 16);
            }
        }
    }
}
