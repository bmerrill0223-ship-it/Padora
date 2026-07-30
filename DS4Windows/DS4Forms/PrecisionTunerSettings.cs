namespace DS4WinWPF.DS4Forms
{
    public class PrecisionTunerSettings
    {
        // ── Mapping & Triggers ───────────────────────────────────────────────
        public bool   HairTriggerEnabled    { get; set; } = false;
        public int    ADSTriggerButton      { get; set; } = 0;   // 0=L2, 1=L1
        public int    FireTriggerButton     { get; set; } = 0;   // 0=R2, 1=R1
        public int    HairTriggerThreshold  { get; set; } = 7;

        // ── Feature enable toggles ──────────────────────────────────────────
        public bool   RSShakeEnabled        { get; set; } = false;
        public bool   LSShakeEnabled        { get; set; } = false;
        public bool   HipfireEnabled        { get; set; } = false;
        public bool   PadoraV1Enabled       { get; set; } = false;
        public bool   RecoilEnabled         { get; set; } = false;
        public bool   SlideCancelEnabled    { get; set; } = false;
        public bool   AutoSprintEnabled     { get; set; } = false;
        public bool   RapidFireEnabled      { get; set; } = false;
        public bool   BunnyHopEnabled       { get; set; } = false;
        public bool   BreathEnabled         { get; set; } = false;
        public bool   YYEnabled             { get; set; } = false;

        // ── RS Shake (Aim Boost) ─────────────────────────────────────────────
        public int    RSShakeActivation     { get; set; } = 1;   // 0=Always,1=ADS,2=ADS+Fire
        public int    RSShakePattern        { get; set; } = 5;   // Figure-8
        public int    RSShakeRadius         { get; set; } = 18;
        public double RSShakeStrength       { get; set; } = 1.3;
        public int    RSShakeSpeed          { get; set; } = 15;

        // ── LS Shake ─────────────────────────────────────────────────────────
        public int    LSShakeActivation     { get; set; } = 0;   // 0=ADS,1=ADS+Fire
        public int    LSShakePattern        { get; set; } = 0;   // 0=MicroJitter,1=Horizontal
        public int    LSShakeRadius         { get; set; } = 10;
        public double LSShakeStrength       { get; set; } = 1.0;
        public int    LSShakeSpeed          { get; set; } = 8;

        // ── Hipfire Assist ───────────────────────────────────────────────────
        public int    HipfirePattern        { get; set; } = 0;
        public double HipfireStrength       { get; set; } = 3.0;
        public double HipfireSpeed          { get; set; } = 5.0;

        // ── PadoraV1 ─────────────────────────────────────────────────────────
        public int    PadoraV1Activation    { get; set; } = 0;   // 0=Always,1=ADS,2=ADS+Fire
        public double AimAssistMultiplier   { get; set; } = 1.8;
        public double AimAssistSmoothness   { get; set; } = 0.88;
        public double StickyAimStrength     { get; set; } = 1.2;

        // ── Anti-Recoil ──────────────────────────────────────────────────────
        public int    RecoilActivation      { get; set; } = 1;   // 0=ADS,1=ADS+Fire
        public double VerticalRecoil        { get; set; } = 18.0;
        public double HorizontalRecoil      { get; set; } = 0.0;

        // ── Slide Cancel ─────────────────────────────────────────────────────
        public int    SlideCancelButton     { get; set; } = 0;   // 0=Circle,1=R3
        public double SlideCancelDelay      { get; set; } = 0.28;

        // ── Auto Sprint ──────────────────────────────────────────────────────
        public int    SprintDelay           { get; set; } = 200;
        public int    SprintDirection       { get; set; } = 0;   // 0=Forward,1=Backward,2=Both

        // ── Rapid Fire ───────────────────────────────────────────────────────
        public int    RapidFireActivation   { get; set; } = 0;   // 0=ADS,1=ADS+Fire
        public int    RapidFireDelay        { get; set; } = 45;

        // ── Bunny Hop ────────────────────────────────────────────────────────
        public int    BunnyHopActivation    { get; set; } = 0;   // 0=HoldCross,1=ADS,2=ADS+Fire
        public int    BunnyHopDelay         { get; set; } = 80;

        // ── Auto Hold Breath ─────────────────────────────────────────────────
        public int    BreathDelay           { get; set; } = 150;
        public int    BreathDuration        { get; set; } = 1000;

        // ── YY Macro ─────────────────────────────────────────────────────────
        public int    YYButton              { get; set; } = 0;   // 0=Y,1=L3,2=R3
        public int    YYDelayMs             { get; set; } = 55;

        public void ResetToDefaults()
        {
            HairTriggerEnabled   = false;
            ADSTriggerButton     = 0;
            FireTriggerButton    = 0;
            HairTriggerThreshold = 7;

            RSShakeEnabled       = false;
            LSShakeEnabled       = false;
            HipfireEnabled       = false;
            PadoraV1Enabled      = false;
            RecoilEnabled        = false;
            SlideCancelEnabled   = false;
            AutoSprintEnabled    = false;
            RapidFireEnabled     = false;
            BunnyHopEnabled      = false;
            BreathEnabled        = false;
            YYEnabled            = false;

            RSShakeActivation    = 1;
            RSShakePattern       = 5;
            RSShakeRadius        = 18;
            RSShakeStrength      = 1.3;
            RSShakeSpeed         = 15;

            LSShakeActivation    = 0;
            LSShakePattern       = 0;
            LSShakeRadius        = 10;
            LSShakeStrength      = 1.0;
            LSShakeSpeed         = 8;

            HipfirePattern       = 0;
            HipfireStrength      = 3.0;
            HipfireSpeed         = 5.0;

            PadoraV1Activation   = 0;
            AimAssistMultiplier  = 1.8;
            AimAssistSmoothness  = 0.88;
            StickyAimStrength    = 1.2;

            RecoilActivation     = 1;
            VerticalRecoil       = 18.0;
            HorizontalRecoil     = 0.0;

            SlideCancelButton    = 0;
            SlideCancelDelay     = 0.28;

            SprintDelay          = 200;
            SprintDirection      = 0;

            RapidFireActivation  = 0;
            RapidFireDelay       = 45;

            BunnyHopActivation   = 0;
            BunnyHopDelay        = 80;

            BreathDelay          = 150;
            BreathDuration       = 1000;

            YYButton             = 0;
            YYDelayMs            = 55;
        }

        // ── Persistence ──────────────────────────────────────────────────────
        // Precision Tuner settings live outside the normal profile XML, in
        // their own small file per controller slot, so they survive closing
        // and reopening the profile editor (and app restarts) instead of
        // resetting to defaults every time a new instance gets constructed.
        private static string FilePath(int deviceNum)
        {
            string dir = System.IO.Path.Combine(DS4Windows.Global.appdatapath, "PrecisionTuner");
            System.IO.Directory.CreateDirectory(dir);
            return System.IO.Path.Combine(dir, $"device{deviceNum}.xml");
        }

        public void Save(int deviceNum)
        {
            if (deviceNum < 0) return;

            try
            {
                var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PrecisionTunerSettings));
                using (var writer = new System.IO.StreamWriter(FilePath(deviceNum)))
                {
                    serializer.Serialize(writer, this);
                }
            }
            catch (System.Exception)
            {
                // Non-fatal - worst case the values just don't persist this time.
            }
        }

        public static PrecisionTunerSettings Load(int deviceNum)
        {
            if (deviceNum < 0) return null;

            string path = FilePath(deviceNum);
            if (!System.IO.File.Exists(path)) return null;

            try
            {
                var serializer = new System.Xml.Serialization.XmlSerializer(typeof(PrecisionTunerSettings));
                using (var reader = new System.IO.StreamReader(path))
                {
                    return serializer.Deserialize(reader) as PrecisionTunerSettings;
                }
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }
}
