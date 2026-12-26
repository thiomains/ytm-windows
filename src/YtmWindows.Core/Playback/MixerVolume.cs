namespace YtmWindows.Core.Playback;

/// <summary>An audio session of the app, which is what the volume mixer of Windows shows as one slider.</summary>
public interface IMixerSession
{
    /// <summary>Different for every session, also for two with the same name.</summary>
    string Id { get; }

    /// <summary>The slider in the volume mixer, 0 to 1.</summary>
    double Volume { get; set; }
}

/// <summary>
/// Keeps the volume the user gave the app in the volume mixer of Windows. Windows remembers it by the ID of the audio
/// session, and MediaPlayer makes up a new one every time the app starts, so it would always be back at 100 %.
/// </summary>
public sealed class MixerVolume(double saved)
{
    /// <summary>Volumes are stored as float; anything smaller than this is rounding and not a change.</summary>
    private const double Tolerance = 0.0005;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, double> _known = [];

    /// <summary>What new sessions get, and what belongs in the settings.</summary>
    public double Volume { get; private set; } = saved;

    /// <summary>
    /// Gives new sessions the volume of the ones before and takes over what the user has changed since the last call.
    /// Each session is compared with its own last volume: after a change of the output device the old one may still be
    /// there, with another volume.
    /// </summary>
    /// <returns>false while there is no session yet.</returns>
    public bool Sync(IEnumerable<IMixerSession> sessions)
    {
        lock (_gate)
        {
            var any = false;
            var added = new List<IMixerSession>();
            foreach (var session in sessions)
            {
                any = true;
                if (!_known.TryGetValue(session.Id, out var last)) { added.Add(session); continue; }
                var now = session.Volume;
                if (Math.Abs(now - last) < Tolerance) continue;
                _known[session.Id] = now;
                Volume = Math.Round(Math.Clamp(now, 0, 1), 3);
            }
            foreach (var session in added)
            {
                session.Volume = Volume;
                _known[session.Id] = Volume;
            }
            return any;
        }
    }
}
