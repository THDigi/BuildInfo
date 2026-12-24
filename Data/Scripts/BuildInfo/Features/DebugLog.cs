using System;
using System.Collections.Generic;
using Digi.ComponentLib;
using Digi.ScreenSpaceUI;
using Sandbox.ModAPI;
using VRageMath;

namespace Digi.BuildInfo.Features
{
    /// <summary>
    /// On-screen debug messages for local mod only.
    /// </summary>
    public class DebugLog : ModComponent
    {
        const int MaxMessages = 10;
        const int MessageExpireTicks = Constants.TicksPerSecond * 5;

        static DebugLog Instance;

        List<LogMsg> LogList;
        RichText Text;
        RichTextBuilder RTB;
        int DrawTick = 0;

        struct LogMsg
        {
            public readonly int ExpiresAt;
            public readonly string CallerName;
            public readonly string Message;
            public readonly bool Log;
            public readonly int Counter;

            public LogMsg(string callerName, string message, bool log, int counter = 1)
            {
                ExpiresAt = Instance.DrawTick + MessageExpireTicks;
                CallerName = callerName;
                Message = message;
                Log = log;
                Counter = counter;
            }
        }

        void Initialize()
        {
            LogList = new List<LogMsg>(MaxMessages);
            Text = new RichText() { DefaultScale = 0.6f, DefaultFont = FontsHandler.BI_SEOutlined };
            RTB = new RichTextBuilder(capacity: 512 * MaxMessages);
        }

        public DebugLog(BuildInfoMod main) : base(main)
        {
            Instance = this;
        }

        public override void RegisterComponent()
        {
        }

        public override void UnregisterComponent()
        {
            Instance = null;
        }

        public static void ClearHUD(object caller)
        {
            Instance?.LogList?.Clear();
            PrintHUD(caller, "(log cleared)");
        }

        /// <summary></summary>
        /// <param name="caller">Object ref you're calling this from, or some generic string identifier</param>
        /// <param name="message">Message to print. Uses <see cref="RichText"/> formatting.</param>
        /// <param name="log">whether to write to BI log</param>
        /// <exception cref="CrashGameException">If anything goes wrong inside</exception>
        public static void PrintHUD(object caller, string message, bool log = false)
        {
            try
            {
                string callerName = "[unspecified]";
                if(caller != null)
                    callerName = caller as string ?? VRage.TypeExtensions.PrettyName(caller.GetType());

                if(Instance == null)
                {
                    if(log) Log.Info($"{callerName}: {message}");
                    return;
                }

                if(Instance.LogList == null)
                    Instance.Initialize();

                var list = Instance.LogList;

                LogMsg? last = (list.Count > 0 ? list[list.Count - 1] : (LogMsg?)null);
                if(last != null && last.Value.CallerName == callerName && last.Value.Message == message)
                {
                    list[list.Count - 1] = new LogMsg(callerName, message, log | last.Value.Log, last.Value.Counter + 1);
                }
                else
                {
                    if(list.Count + 1 > MaxMessages)
                        list.RemoveAt(0);

                    list.Add(new LogMsg(callerName, message, log));

                    if(log) Log.Info($"{callerName}: {message}");
                }

                Instance.UpdateText();
            }
            catch(Exception e)
            {
                throw new CrashGameException(e.ToString());
            }
        }

        void UpdateText()
        {
            if(LogList == null)
                return;

            RTB.Start();

            foreach(LogMsg line in LogList)
            {
                TimeSpan time = TimeSpan.FromSeconds(line.ExpiresAt / 60);

                RTB.Color(Color.Gray).Text(time.ToString(@"hh\:mm\:ss")).Text("  ");
                RTB.Color(new Color(55, 200, 155)).Text(line.CallerName).Text(": ");
                RTB.Color(Color.White).Text(line.Message);

                if(line.Counter > 1)
                    RTB.Color(Color.Orange).Text(" x").Number(line.Counter);

                RTB.CleanLine();
            }

            RTB.Finish(Text);

            Text.Layout();

            SetUpdateMethods(UpdateFlags.UPDATE_DRAW, LogList.Count > 0);
        }

        public override void UpdateDraw()
        {
            if(LogList == null || LogList.Count == 0)
                return;

            DrawTick++;

            bool changed = false;

            while(LogList.Count > 0 && LogList[0].ExpiresAt <= DrawTick)
            {
                var item = LogList[0];
                if(item.Log && item.Counter > 1)
                    Log.Info($"{item.CallerName}: {item.Message} (x{item.Counter})");

                LogList.RemoveAt(0);
                changed = true;
            }

            if(changed)
                UpdateText();

            Text.Draw(MyScreenSpaceLayer.AboveEverything, new Vector2(0, 0));
        }
    }
}