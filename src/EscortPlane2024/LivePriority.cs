namespace EscortPlane2024;

// UI-thread governor. Use the actual relay round trip, including time spent
// waiting in the live send queue. Learn normal latency outside uploads.
internal sealed class LivePriority
{
    private readonly Queue<double> baseline = new();
    private DateTimeOffset lastPong, holdUntil, parkedSince, observeUntil;
    private int good;
    internal double NormalMs { get; private set; }
    internal double LastMs { get; private set; }
    internal int Pauses { get; private set; }
    internal DateTimeOffset LastPong => lastPong;
    internal void Reset()
    {
        baseline.Clear(); lastPong = holdUntil = parkedSince = observeUntil = default;
        NormalMs = LastMs = 0; good = Pauses = 0;
    }
    internal void Pong(DateTimeOffset now, double ms)
    {
        if (lastPong != default && now - lastPong > TimeSpan.FromSeconds(2.5)) Pause(now);
        lastPong = now; LastMs = ms;
        if (!double.IsFinite(ms) || ms < 0 || ms >= 180 ||
            (baseline.Count >= 3 && ms > NormalMs + Math.Max(40, NormalMs * .6)))
        {
            // Relearn a persistent change of network after the upload and
            // observation interval, keeping the absolute ceiling in force.
            if (ms >= 0 && ms < 180 && now > observeUntil && now < holdUntil)
            {
                baseline.Enqueue(ms);
                if (baseline.Count > 30) baseline.Dequeue();
                NormalMs = baseline.Order().ElementAt(baseline.Count / 2);
            }
            Pause(now); return;
        }
        good = Math.Min(good + 1, 10);
        if (now <= observeUntil) return;
        baseline.Enqueue(ms);
        if (baseline.Count > 30) baseline.Dequeue();
        NormalMs = baseline.Order().ElementAt(baseline.Count / 2);
    }
    private void Pause(DateTimeOffset now)
    {
        if (now >= holdUntil) Pauses++;
        holdUntil = now.AddSeconds(15); good = 0;
    }
    internal UploadPolicy Evaluate(DateTimeOffset now, bool stationary, bool sending, bool backlog)
    {
        if (!stationary) parkedSince = default;
        else if (parkedSince == default) parkedSince = now;
        if (sending) observeUntil = now.AddSeconds(2);
        if (backlog || (lastPong != default && now - lastPong > TimeSpan.FromSeconds(2.5))) Pause(now);
        if (now < holdUntil || good < 3 || baseline.Count < 3 || lastPong == default)
            return UploadPolicy.Paused;
        return stationary && now - parkedSince >= TimeSpan.FromSeconds(3) ? UploadPolicy.Parked : UploadPolicy.Flying;
    }
}
internal enum UploadPolicy { Paused, Flying, Parked }
