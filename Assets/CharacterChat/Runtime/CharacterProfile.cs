using UnityEngine;

namespace CharacterChat
{
    [CreateAssetMenu(menuName = "Character Chat/Profile", fileName = "CharacterProfile")]
    public sealed class CharacterProfile : ScriptableObject
    {
        public string characterName = "キャラクター";

        public const string DefaultTitle = "ユズ先輩のありがたい推薦";
        public string windowTitle; // Inspectorは上書きしたい時だけ入力
        public string DisplayTitle =>
            string.IsNullOrWhiteSpace(windowTitle) ? DefaultTitle : windowTitle; [TextArea] public string greeting;

        public string thinkingMessage = "考え中…";
        public Font font;
        public Texture2D neutralNormal, smirkNormal, frownNormal;
        public Texture2D neutralDrunk, smirkDrunk, frownDrunk;

        public Texture2D Portrait(string expression, bool drunk)
        {
            switch (expression)
            {
                case "smirk": return drunk ? smirkDrunk : smirkNormal;
                case "frown": return drunk ? frownDrunk : frownNormal;
                default: return drunk ? neutralDrunk : neutralNormal;
            }
        }
    }
}
