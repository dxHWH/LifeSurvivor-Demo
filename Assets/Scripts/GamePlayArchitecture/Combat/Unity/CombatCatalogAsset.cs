using System;
using System.Linq;
using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>场景/会话持有的配置集合。每次新局完成校验并深拷贝；运行中的配置不是热更新接口。</summary>
    [CreateAssetMenu(menuName = "Gameplay/Combat/Catalog")]
    public sealed class CombatCatalogAsset : ScriptableObject
    {
        public CombatDefinitionAsset[] Definitions = Array.Empty<CombatDefinitionAsset>();

        public CombatCatalog CreateRuntimeCatalog()
        {
            if (Definitions == null || Definitions.Any(x => x == null))
            {
                throw new InvalidOperationException("Catalog contains missing assets.");
            }

            return new CombatCatalog(Definitions.Select(x => x.Definition));
        }
    }
}
