namespace DS4WinWPF.DS4Forms.Remote
{
    /// <summary>
    /// Wire format for messages exchanged between Padora and the mobile
    /// remote-control page, over the WebSocket connection.
    ///
    /// Kept intentionally flat/simple (one message shape, both directions)
    /// so the JS side and C# side both do a single JSON.parse/deserialize
    /// per message, no envelope nesting.
    ///
    /// "field" values map 1:1 to ProfileSettingsViewModel property names
    /// for the fields this phase supports, e.g. "LSDeadZone", "RSRotation".
    /// This keeps the mapping obvious to extend later - adding a new
    /// synced field is just adding another case in RemoteControlServer's
    /// switch, no new message shape needed.
    /// </summary>
    public class RemoteSyncMessage
    {
        // "set"    - phone -> PC: user changed a control, apply this value
        // "state"  - PC -> phone: full current value for a field (sent on
        //            connect for every supported field, and whenever the
        //            desktop UI changes something so the phone stays synced)
        public string type { get; set; }

        public string field { get; set; }

        // Values are passed as strings and parsed/formatted per-field on
        // the C# side (some fields are double, some int, some bool) -
        // avoids needing a discriminated JSON value type for this small
        // a set of fields.
        public string value { get; set; }
    }
}
