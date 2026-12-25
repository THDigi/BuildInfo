using System.Text;
using Digi.BuildInfo.Utilities;
using Sandbox.ModAPI;
using VRage.Game;
using VRageMath;

namespace Digi.BuildInfo.Features.ChatCommands
{
    public class CommandMeasureText : Command
    {
        public CommandMeasureText() : base("measure")
        {
        }

        public override void PrintHelp(StringBuilder sb)
        {
            if(BuildInfoMod.IsDevMod)
            {
                AppendCommands(sb, "<text>");
                sb.Append("  Measures given text with TextAPI.").NewLine();
            }
        }

        public override void Execute(Arguments args)
        {
            string text = args.GetRestAsText(0);

            Vector2D size = Main.TextAPI.GetStringSize(text);
            Vector2D spaceSize = Main.TextAPI.GetStringSize(" ");
            double spacesWidth = size.X / spaceSize.X;

            Vector2 sizeAPI = MyScreenSpaceText.Measure(MyFontEnum.White, text, 1f);
            Vector2 spaceSizeAPI = MyScreenSpaceText.Measure(MyFontEnum.White, " ", 1f);
            float spacesWidthAPI = sizeAPI.X / spaceSizeAPI.X;

            PrintChat($@"Text size for: ""{text}""
TextAPI: X={size.X:N6}, Y={size.Y:N6}, spaces-width={spacesWidth:N3}
Game: x={sizeAPI.X:N6}, Y={sizeAPI.Y:N6}, spaces-width={spacesWidthAPI:N3}", FontsHandler.GreenSh);
        }
    }
}