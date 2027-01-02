using UnityEngine;
namespace Aftermath.Prototype
{
    public sealed class InterfacePublication:ScriptableObject {
        public InterfaceLayout layout;
        public InterfaceTheme theme;
        public InterfaceTheme[] choices;
    }
}
