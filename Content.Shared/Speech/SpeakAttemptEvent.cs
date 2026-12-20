namespace Content.Shared.Speech
{
    public sealed class SpeakAttemptEvent : CancellableEntityEventArgs
    {
        public SpeakAttemptEvent(EntityUid uid, bool localWhisper = false)
        {
            Uid = uid;
            LocalWhisper = localWhisper;
        }

        public EntityUid Uid { get; }

        /// <summary>Only player speech delivered locally as a whisper, never radio or ordinary speech.</summary>
        public bool LocalWhisper { get; }
    }
}
