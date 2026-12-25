using System.Text;
using Digi.BuildInfo.Utilities;

namespace Digi.BuildInfo.Features.ChatCommands
{
    public class CommandDev : Command
    {
        public CommandDev() : base("dev")
        {
        }

        public override void PrintHelp(StringBuilder sb)
        {
            if(BuildInfoMod.IsDevMod)
            {
                sb.Append(PrimaryCommand).Append(" guievents [on|off]").NewLine();
                sb.Append("  Various development helping things").NewLine();
            }
        }

        public override void Execute(Arguments args)
        {
            // allow to be used by players if they know about it

            string subCmd = args.Get(0);
            switch(subCmd)
            {
                case "guievents":
                {
                    if(args.Get(1) == "on")
                    {
                        Main.GUIMonitor.LogEvents = true;
                    }
                    else if(args.Get(1) == "off")
                    {
                        Main.GUIMonitor.LogEvents = false;
                    }
                    else
                    {
                        Main.GUIMonitor.LogEvents = !Main.GUIMonitor.LogEvents;
                    }

                    PrintChat($"guievents set as {(Main.GUIMonitor.LogEvents ? "on" : "off")}");
                    break;
                }

                default:
                    PrintChat($"Unknown sub-command: {subCmd}", FontsHandler.RedSh);
                    PrintHelpToChat();
                    break;
            }
        }
    }
}