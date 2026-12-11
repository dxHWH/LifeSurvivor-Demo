using UnityEngine;

namespace LifeSurvivor
{
    /// <summary>
    /// 将正交摄像机在 XY 平面的可见矩形向外扩一圈，再在外圈周长上随机选一个点。
    /// 只计算坐标，不创建敌人、不操作对象池；因此可以单独验证宽高比、缩放和旋转。
    /// </summary>
    public static class OffscreenSpawnArea
    {
        /// <summary>尝试得到屏幕外的世界坐标；不支持的相机或不可见的平面返回 false。</summary>
        /// <param name="camera">基本正对 XY 平面的正交摄像机，允许绕 Z 轴旋转。</param>
        /// <param name="planeZ">敌人出生平面的 Z，通常与玩家相同。</param>
        /// <param name="margin">外扩距离，单位为世界单位；应大于敌人图形的外接半径。</param>
        /// <param name="position">成功时返回出生点；失败时保持默认值，调用方不能使用它生成。</param>
        /// <returns>是否成功计算出生点。</returns>
        public static bool TrySample(Camera camera, float planeZ, float margin, out Vector3 position)
        {
            position = default;
            // 本游戏按 XY 平面设计。透视相机或明显倾斜的相机不满足下方矩形计算的前提。
            if (camera == null || !camera.orthographic || margin <= 0f
                || Mathf.Abs(camera.transform.forward.z) < 0.9999f)
            {
                return false;
            }

            // ViewportToWorldPoint 的第三项是沿摄像机前方的距离，不是世界坐标 Z。
            // 由 cameraZ + forwardZ * depth = planeZ 解出 depth；同时兼容朝 +Z 和 -Z 观察。
            float depth = (planeZ - camera.transform.position.z) / camera.transform.forward.z;
            if (depth <= camera.nearClipPlane || depth >= camera.farClipPlane)
            {
                return false;
            }

            // 视口 (0.5, 0.5) 是画面中心。正交 Size 是可见半高，半宽 = 半高 × 宽高比。
            // 给半宽、半高都加 margin，得到围绕整个画面的外扩矩形。
            Vector3 center = camera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth));
            float halfWidth = camera.orthographicSize * camera.aspect + margin;
            float halfHeight = camera.orthographicSize + margin;
            // 在总周长上均匀采样，长边自然获得更多出生点，保持每单位边长的密度一致。
            // 例如宽屏的上下边比左右边长，就不应该简单地对四条边各给 25% 的概率。
            float distance = Random.value * 4f * (halfWidth + halfHeight);
            Vector2 local;
            // 从左上角顺时针沿“上 → 右 → 下 → 左”走 distance；每越过一条边就扣掉边长。
            // 下方 else-if 会修改 distance，最后一条边使用的是扣掉前两边后的剩余距离。
            if (distance < 2f * halfWidth)
            {
                local = new Vector2(-halfWidth + distance, halfHeight);
            }
            else if ((distance -= 2f * halfWidth) < 2f * halfHeight)
            {
                local = new Vector2(halfWidth, halfHeight - distance);
            }
            else if ((distance -= 2f * halfHeight) < 2f * halfWidth)
            {
                local = new Vector2(halfWidth - distance, -halfHeight);
            }
            else
            {
                local = new Vector2(-halfWidth, -halfHeight + distance - 2f * halfWidth);
            }

            // local 是摄像机右、上方向的偏移；用其方向向量转回世界坐标，支持镜头绕 Z 旋转。
            position = center + camera.transform.right * local.x + camera.transform.up * local.y;
            position.z = planeZ;
            return true;
        }
    }
}
