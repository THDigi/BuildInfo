using System;
using System.IO;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;

namespace Digi
{
    /// <summary>
    /// Custom crash window with author information (edit <see cref="AuthorContactInfo"/>)
    /// <para>Requires the Data\Localization\MyTexts.override.resx file!</para>
    /// </summary>
    internal class ModCrash
    {
        public static string AuthorContactInfo = "Either on the workshop page or on discord: @m_digi";

        [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
        class TmpSession : MySessionComponentBase
        {
            public static TmpSession Instance;

            public TmpSession()
            {
                Instance = this;
            }

            protected override void UnloadData()
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Crash the game with a custom message.
        /// </summary>
        /// <param name="innerException">The actual error.</param>
        /// <param name="schedule">Uses <see cref="IMyUtilities.InvokeOnGameThread(Action, string, int, int)"/> to ensure crashing, useful for loading screen or threads.</param>
        /// <exception cref="ModCrashedException"></exception>
        public static void Throw(IMyModContext context, Exception innerException, bool schedule = false)
        {
            FakeContext fakeContext = new FakeContext();

            // {0} in the localized string (Data\Localization\MyTexts.override.resx)
            fakeContext.ModName = $"{context.ModName} ({context.ModServiceName}:{context.ModItem.PublishedFileId})";

            // {1}
            fakeContext.ModServiceName = $"Error: {innerException.Message}" +
                                         "\n\nPlease send the SE log file to the author." +
                                         $"\n{AuthorContactInfo}" +
                                         "\nThe log file: ";

            // {2}
            fakeContext.ModId = "log";

            // and {3} is hardcoded to "log".

            // now override the localization of that with a better formatted message (but only english).

            string folder = Path.Combine(context.ModPathData, "Localization");

            // this method loads all MyCommonTexts/MyCoreTexts/MyTexts prefixed files from the given folder.
            // if culture is not null it would also load the same prefixed files with `Prefix.Culture.resx`
            // if culture and subculture are not null, aside from loading the culture one it also loads `Prefix.Culture-Subculture.resx`.
            MyTexts.LoadTexts(folder, cultureName: "override", subcultureName: null);

            if(schedule)
            {
                MyAPIGateway.Utilities.InvokeOnGameThread(() =>
                {
                    throw new ModCrashedException(innerException, fakeContext);
                });
            }
            else
            {
                throw new ModCrashedException(innerException, fakeContext);
            }
        }

        class FakeContext : IMyModContext
        {
            public string ModName { get; set; }
            public string ModId { get; set; }
            public string ModServiceName { get; set; }
            public string ModPath { get; set; } = string.Empty;
            public string ModPathData { get; set; } = string.Empty;
            public bool IsBaseGame { get; set; } = false;
            public MyObjectBuilder_Checkpoint.ModItem ModItem { get; set; }
        }
    }
}
