namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The <i>SimuLean</i> menu of Unity's menu bar: every entry is written from <see cref="Root"/> and a section's first
    /// priority. Unity draws a line between entries whose priorities are more than 10 apart, so the sections are the
    /// menu's groups: the windows, what is done to the scene, what the views show, the maintenance and, last, the guide.
    /// </summary>
    public static class SimuLeanMenu
    {
        public const string Root = "SimuLean/";
        public const string Checks = Root + "Maintenance/";
        public const string Developer = Checks + "Developer/";

        /// <summary>For the entries that change the scene: what is changed in Play is lost when it stops, or refused by Unity.</summary>
        internal static bool CanEdit => !UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode;

        public const int Windows = 1, Scene = 100, Views = 200, Maintenance = 300, Help = 400;
    }
}
