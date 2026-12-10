using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;

internal sealed class MusicPlayback : IDisposable {
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    readonly Task monitor;
    volatile bool playing;

    internal MusicPlayback() {
        var token = stop.Token;
        monitor = Task.Run(() => Monitor(token));
    }

    internal bool Playing { get { return playing; } }

    async Task Monitor(CancellationToken token) {
        GlobalSystemMediaTransportControlsSessionManager manager = null;
        while (!token.IsCancellationRequested) {
            int interval = 300;
            try {
                if (manager == null) {
                    manager = await Read(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 5000, token)
                        .ConfigureAwait(false);
                }
                playing = await HasPlayingMusic(manager, token).ConfigureAwait(false);
            } catch (Exception error) {
                if (token.IsCancellationRequested) return;
                Debug.WriteLine(error);
                playing = false;
                manager = null;
                interval = 3000;
            }
            try {
                await Task.Delay(interval, token).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return;
            }
        }
    }

    static async Task<T> Read<T>(IAsyncOperation<T> request, int timeoutMs, CancellationToken token) {
        var operation = (IAsyncInfo)request;
        var elapsed = Stopwatch.StartNew();
        try {
            while (operation.Status == AsyncStatus.Started) {
                if (elapsed.ElapsedMilliseconds >= timeoutMs) throw new TimeoutException("Windows media request did not respond.");
                await Task.Delay(30, token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested();
            return request.GetResults();
        } finally {
            if (operation.Status == AsyncStatus.Started) operation.Cancel();
            else operation.Close();
        }
    }

    static async Task<bool> HasPlayingMusic(GlobalSystemMediaTransportControlsSessionManager manager, CancellationToken token) {
        var untyped = new List<GlobalSystemMediaTransportControlsSession>();
        foreach (var session in manager.GetSessions()) {
            try {
                var info = session.GetPlaybackInfo();
                if (info == null || info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                if (info.PlaybackType == MediaPlaybackType.Music) return true;
                if (HasNoType(info.PlaybackType)) untyped.Add(session);
            } catch (COMException) {
                // A player can close after Windows returns the list of sessions.
            }
        }
        var pending = new List<Task<bool>>(untyped.Count);
        foreach (var session in untyped) pending.Add(HasTrackMetadata(session, token));
        bool found = false;
        foreach (var result in await Task.WhenAll(pending).ConfigureAwait(false)) found |= result;
        return found;
    }

    static bool HasNoType(MediaPlaybackType? type) {
        return !type.HasValue || type.Value == MediaPlaybackType.Unknown;
    }

    static async Task<bool> HasTrackMetadata(GlobalSystemMediaTransportControlsSession session, CancellationToken token) {
        try {
            // Some players publish the media type only with the current track's properties.
            var track = await Read(session.TryGetMediaPropertiesAsync(), 400, token).ConfigureAwait(false);
            if (track == null) return false;
            bool music = track.PlaybackType == MediaPlaybackType.Music || (HasNoType(track.PlaybackType)
                && !String.IsNullOrWhiteSpace(track.Title) && !String.IsNullOrWhiteSpace(track.Artist)
                && (!String.IsNullOrWhiteSpace(track.AlbumTitle) || track.TrackNumber > 0));
            if (!music) return false;

            // Playback can pause or switch to a video while the metadata request is in flight.
            var current = session.GetPlaybackInfo();
            return current != null && current.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing
                && (current.PlaybackType == MediaPlaybackType.Music || HasNoType(current.PlaybackType));
        } catch (COMException) {
            // Ignore a session that disappeared while updating.
        } catch (OperationCanceledException) {
            token.ThrowIfCancellationRequested();
        } catch (TimeoutException) {
            // One slow session must not prevent other players from being detected.
        }
        return false;
    }

    public void Dispose() {
        stop.Cancel();
        monitor.ContinueWith(task => stop.Dispose(), TaskScheduler.Default);
    }
}

// A fallback for players that don't identify their content to Windows. Use a
// few seconds of repeated musical accents rather than a single loud sound.
internal sealed class RhythmGate {
    internal const int Bands = 18;
    const int StepMs = 40;
    const int Window = 96;
    readonly double[] previous = new double[Bands];
    readonly double[] onsets = new double[Window];
    readonly bool[] fullSpectrum = new bool[Window];
    int write, samples;
    long nextSample, nextCheck;
    long lastAudible = -1000, holdUntil;

    internal bool Due(long now) { return now >= nextSample; }

    internal bool Detected(long now) { return now < holdUntil && now - lastAudible < 650; }

    internal void Observe(long now, double[] levels) {
        if (now - nextSample > 160) Reset();
        nextSample = now - now % StepMs + StepMs;

        double bass = 0, middle = 0, treble = 0, flux = 0;
        for (int i = 0; i < Bands; i++) {
            double level = levels == null ? 0 : levels[i];
            flux += Math.Max(0, level - previous[i]) * (i < 5 ? 2 : 1);
            previous[i] = level;
            if (i < 5) bass = Math.Max(bass, level);
            else if (i < 12) middle = Math.Max(middle, level);
            else treble = Math.Max(treble, level);
        }
        if (Math.Max(bass, Math.Max(middle, treble)) >= .24) lastAudible = now;
        else if (now - lastAudible >= 650) Reset();

        onsets[write] = flux / 23;
        fullSpectrum[write] = bass >= .28 && middle >= .30 && treble >= .20;
        write = (write + 1) % Window;
        samples = Math.Min(samples + 1, Window);
        if (samples < 65 || now < nextCheck) return;
        nextCheck = now + 200;
        if (HasRepeatedAccents()) holdUntil = now + 2300;
    }

    void Reset() {
        Array.Clear(previous, 0, previous.Length);
        samples = write = 0;
        holdUntil = 0;
    }

    bool HasRepeatedAccents() {
        double mean = 0;
        int wide = 0;
        for (int i = 0; i < samples; i++) {
            int index = (write + Window - samples + i) % Window;
            mean += onsets[index];
            if (fullSpectrum[index]) wide++;
        }
        mean /= samples;
        if (mean < .012 || wide < samples * .55) return false;

        // Require matching accents across two consecutive beat intervals.
        // The lag range at 25 samples/second covers roughly 58–214 BPM.
        for (int lag = 7; lag <= Math.Min(26, samples / 3); lag++) {
            if (Correlation(lag, mean) >= .34 && Correlation(lag * 2, mean) >= .23) return true;
        }
        return false;
    }

    double Correlation(int lag, double mean) {
        double together = 0, left = 0, right = 0;
        int start = (write + Window - samples) % Window;
        for (int i = lag; i < samples; i++) {
            double a = onsets[(start + i) % Window] - mean;
            double b = onsets[(start + i - lag) % Window] - mean;
            together += a * b;
            left += a * a;
            right += b * b;
        }
        return left * right > 1e-9 ? together / Math.Sqrt(left * right) : 0;
    }
}

