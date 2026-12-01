using Sandbox.Game.Components;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace Digi.BuildInfo.Features.HUD
{
    public class FoodStat : UnitFormatStatBase
    {
        public FoodStat() : base("player_food")
        {
        }

        protected override void UpdateBeforeSim(ref float current, ref float min, ref float max)
        {
            IMyCharacter chr = MyAPIGateway.Session?.Player?.Character;
            if(chr == null)
                return;

            MyCharacterStatComponent statComp = chr.Components.Get<MyCharacterStatComponent>()
                                             ?? chr.Components.Get<MyEntityStatComponent>() as MyCharacterStatComponent;
            if(statComp == null)
                return;

            if(!Main.Config.FoodOverride.Value)
            {
                current = statComp.FoodRatio;
                min = 0;
                max = 1;
            }
            else
            {
                current = statComp.Food.Value;
                min = statComp.Food.MinValue;
                max = statComp.Food.MaxValue;
            }
        }

        protected override string ValueAsString()
        {
            if(!Main.Config.FoodOverride.Value)
                return $"{CurrentValue * 100f:0}"; // as per MyStatPlayerFood

            return base.ValueAsString();
        }
    }
}
