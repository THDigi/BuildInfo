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
            current = 0f;
            min = 0f;
            max = 1f;

            IMyCharacter chr = MyAPIGateway.Session?.Player?.Character;
            if(chr == null)
                return;

            MyCharacterStatComponent statComp = chr.Components.Get<MyCharacterStatComponent>()
                                             ?? chr.Components.Get<MyEntityStatComponent>() as MyCharacterStatComponent;

            var foodStat = statComp?.Food;
            if(foodStat == null)
                return;

            if(!Main.Config.FoodOverride.Value)
            {
                current = statComp.FoodRatio;
                min = 0f;
                max = 1f;
            }
            else
            {
                current = foodStat.Value;
                min = foodStat.MinValue;
                max = foodStat.MaxValue;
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
