using UnityEngine;

namespace GamePlayArchitecture.Combat
{
    /// <summary>稳定的 Unity 资产外壳。CSV 只管理 Data，策划备注和 Unity 引用不会在导入时被覆盖。</summary>
    public abstract class CombatDefinitionAsset : ScriptableObject
    {
        [SerializeField, TextArea]
        private string editorNotes;

        public abstract Definition Definition
        {
            get;
        }

        public abstract void SetDefinition(Definition value);
    }
}
