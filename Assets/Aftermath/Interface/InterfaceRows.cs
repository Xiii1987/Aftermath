using System.Collections.Generic;
using UnityEngine;
namespace Aftermath.Prototype
{
    // Optional content component on a vertical/grid container. Recycle cards by index.
    public sealed class InterfaceRows:MonoBehaviour {
        public InterfaceElement template;
        class Card {
            public GameObject root;
            public InterfaceBinding[] bindings;
            public InterfaceElement[] elements;
            public SurvivorCommands commands;
            public InterfaceTheme theme;
        }
        readonly List<Card> cards=new List<Card>();
        internal void Sync(AftermathGame game,IList<SurvivorActor> people,InterfaceTheme theme,InterfacePanel panel){
            if(!template)return;
            while(cards.Count<people.Count){
                var g=Instantiate(template.gameObject,transform,false);
                cards.Add(new Card{root=g,bindings=g.GetComponentsInChildren<InterfaceBinding>(true),elements=g.GetComponentsInChildren<InterfaceElement>(true)});
            }
            for(int i=0;i<cards.Count;i++){
                var c=cards[i];bool visible=i<people.Count;
                if(c.root.activeSelf!=visible)c.root.SetActive(visible);
                if(!visible){if(c.commands!=null){foreach(var b in c.bindings)b.Bind(null);c.commands=null;}continue;}
                if(theme!=c.theme){foreach(var e in c.elements)e.Apply(theme);c.theme=theme;}
                if(c.commands?.actor!=people[i]){
                    c.commands=new SurvivorCommands(game,people[i]);
                    foreach(var b in c.bindings){
                        if(b.target==BindingTarget.Row)b.Bind(c.commands);
                        if(b.target==BindingTarget.Panel)b.Bind(panel);
                        if(b.target==BindingTarget.Game)b.Bind(game);
                    }
                }
                game.DisplayInterface(c.bindings,people[i]);
            }
        }
    }
}
