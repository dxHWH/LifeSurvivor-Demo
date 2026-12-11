using System;
using System.Collections.Generic;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    public interface ICombatDisplacementReceiver
    {
        void BeginKnockback(long buffHandle, Vector2 direction, float speed);
    }
    /// <summary>仅显示已结算结果的直接接口，不向玩法事件总线发布命中或状态消息。</summary>
    public interface IAmmunitionPresentation
    {
        void ShowAmmunitionImpact(CombatIdentity source, Vector3 origin, Vector3 end, float radius, bool lightning);
        void ShowLightningChain(CombatIdentity source, IReadOnlyList<LightningNode> path);
    }

    /// <summary>角色显示中心只供特效挂接，不改变物理碰撞、射程和伤害目标。</summary>
    public interface ICombatEffectAnchor
    {
        Vector3 EffectAnchor
        {
            get;
        }
    }

    /// <summary>只保存本次出生身份与世界位置，不持有可能已归还对象池的 Transform。</summary>
    public readonly struct LightningNode
    {
        public readonly CombatIdentity Identity;
        public readonly Vector3 Position;

        public LightningNode(CombatIdentity identity, Vector3 position)
        {
            Identity = identity;
            Position = position;
        }
    }

    public static class LightningChainPath
    {
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private static bool Valid(Vector3 point) => Finite(point.x) && Finite(point.y) && Finite(point.z);

        /// <summary>从命中者开始，每次取最近的未连接敌人；等距按出生序号稳定排序，不改变伤害顺序。</summary>
        public static LightningNode[] Order(LightningNode origin, IEnumerable<LightningNode> triggered)
        {
            if (origin.Identity.Session == Guid.Empty || !Valid(origin.Position) || triggered == null)
            {
                return Array.Empty<LightningNode>();
            }

            var remaining = new List<LightningNode>();
            var seen = new HashSet<CombatIdentity>();
            bool any = false;
            foreach (var node in triggered)
            {
                if (node.Identity.Session != origin.Identity.Session || !Valid(node.Position) || !seen.Add(node.Identity))
                {
                    continue;
                }

                any = true;
                if (!node.Identity.Equals(origin.Identity))
                {
                    remaining.Add(node);
                }
            }
            if (!any)
            {
                return Array.Empty<LightningNode>();
            }

            var path = new List<LightningNode>(remaining.Count + 1)
            {
                origin
            };
            while (remaining.Count != 0)
            {
                var from = path[path.Count - 1].Position;
                int best = 0;
                double nearest = double.PositiveInfinity;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double x = remaining[i].Position.x - from.x;

                    double y = remaining[i].Position.y - from.y;
                    double distance = x * x + y * y;
                    if (distance < nearest || (distance == nearest && remaining[i].Identity.Birth < remaining[best].Identity.Birth))
                    {
                        nearest = distance;
                        best = i;
                    }
                }
                path.Add(remaining[best]);
                remaining.RemoveAt(best);
            }
            return path.ToArray();
        }
    }
}
