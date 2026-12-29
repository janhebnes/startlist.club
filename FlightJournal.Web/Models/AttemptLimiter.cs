using System;
using System.Collections.Generic;
using System.Linq;

namespace FlightJournal.Web.Models
{
    /// <summary>How many attempts are allowed within a time, and how long the pause is when they are used up.</summary>
    public sealed class AttemptLimit
    {
        public AttemptLimit(string kind, int allowed, TimeSpan window, TimeSpan pause = default(TimeSpan))
        {
            Kind = kind;
            Allowed = allowed;
            Window = window;
            Pause = pause;
        }

        public string Kind { get; }
        public int Allowed { get; }
        public TimeSpan Window { get; }
        /// <summary>Counted from the last allowed attempt. Without one, attempts open again as the earlier ones leave the window.</summary>
        public TimeSpan Pause { get; }

        public AttemptCount For(string key)
        {
            return new AttemptCount(this, key);
        }
    }

    /// <summary>One count: a limit, and the account, number or sign-in it is kept for.</summary>
    public struct AttemptCount
    {
        public AttemptCount(AttemptLimit limit, string key)
        {
            Limit = limit;
            Key = key;
        }

        public AttemptLimit Limit { get; }
        public string Key { get; }
    }

    /// <summary>One attempt that has been counted. It can be given back when it turns out to be right.</summary>
    public sealed class Attempt
    {
        internal Attempt(DateTime at, AttemptCount[] counts)
        {
            At = at;
            Counts = counts;
        }

        internal DateTime At { get; }
        internal AttemptCount[] Counts { get; }
    }

    /// <summary>
    /// Counts attempts in memory. A restart clears the counts, and several instances of the site would each have their own.
    /// Accounts and numbers are only kept here; a reached limit is reported by its kind alone.
    /// </summary>
    public sealed class AttemptLimiter
    {
        private sealed class Bucket
        {
            public readonly List<Attempt> Attempts = new List<Attempt>();
            public bool Reported;
        }

        public static readonly AttemptLimiter Shared = new AttemptLimiter(() => DateTime.UtcNow, kind =>
            new Microsoft.ApplicationInsights.TelemetryClient().TrackEvent("CodeLimitReached", new Dictionary<string, string> { ["limit"] = kind }));

        private readonly object _lock = new object();
        private readonly Dictionary<(AttemptLimit Limit, string Key), Bucket> _buckets = new Dictionary<(AttemptLimit Limit, string Key), Bucket>();
        private readonly Func<DateTime> _utcNow;
        private readonly Action<string> _limitReached;
        private DateTime _nextCleanup;

        public AttemptLimiter(Func<DateTime> utcNow, Action<string> limitReached = null)
        {
            _utcNow = utcNow;
            _limitReached = limitReached;
        }

        internal DateTime UtcNow => _utcNow();

        internal int StoredCounts
        {
            get
            {
                lock (_lock)
                    return _buckets.Count;
            }
        }

        /// <summary>The first of the limits that is used up, or null when an attempt is allowed. Counts nothing.</summary>
        public AttemptLimit Blocking(params AttemptCount[] counts)
        {
            lock (_lock)
                return Blocking(counts, _utcNow());
        }

        /// <summary>
        /// Counts one attempt on all the counts, or none of them and returns null when one is used up. Call it before the attempt is
        /// checked, so many requests at once can't get past the limit.
        /// </summary>
        public Attempt TryBegin(out AttemptLimit blocking, params AttemptCount[] counts)
        {
            lock (_lock)
            {
                var now = _utcNow();
                CleanUp(now);
                blocking = Blocking(counts, now);
                if (blocking != null)
                    return null;

                var attempt = new Attempt(now, counts);
                foreach (var count in counts)
                {
                    if (!_buckets.TryGetValue((count.Limit, count.Key), out var bucket))
                        _buckets[(count.Limit, count.Key)] = bucket = new Bucket();
                    bucket.Attempts.Add(attempt);
                }
                return attempt;
            }
        }

        /// <summary>Takes back one attempt. The others stay counted.</summary>
        public void GiveBack(Attempt attempt)
        {
            lock (_lock)
            {
                foreach (var count in attempt.Counts)
                    if (_buckets.TryGetValue((count.Limit, count.Key), out var bucket))
                        bucket.Attempts.Remove(attempt);
            }
        }

        private AttemptLimit Blocking(AttemptCount[] counts, DateTime now)
        {
            foreach (var count in counts)
            {
                if (!_buckets.TryGetValue((count.Limit, count.Key), out var bucket))
                    continue;
                if (!IsUsedUp(bucket.Attempts, count.Limit, now))
                {
                    bucket.Reported = false;
                    continue;
                }
                if (!bucket.Reported)
                {
                    bucket.Reported = true;
                    _limitReached?.Invoke(count.Limit.Kind);
                }
                return count.Limit;
            }
            return null;
        }

        private static bool IsUsedUp(List<Attempt> attempts, AttemptLimit limit, DateTime now)
        {
            for (var last = limit.Allowed - 1; last < attempts.Count; last++)
            {
                var first = attempts[last - limit.Allowed + 1].At;
                if (attempts[last].At - first < limit.Window && (now < first + limit.Window || now < attempts[last].At + limit.Pause))
                    return true;
            }
            return false;
        }

        private void CleanUp(DateTime now)
        {
            if (now < _nextCleanup)
                return;
            _nextCleanup = now.AddMinutes(1);
            foreach (var entry in _buckets.ToList())
            {
                var limit = entry.Key.Limit;
                entry.Value.Attempts.RemoveAll(a => a.At + limit.Window + limit.Pause <= now);
                if (entry.Value.Attempts.Count == 0)
                    _buckets.Remove(entry.Key);
            }
        }
    }

    /// <summary>The limits for codes: confirming a phone number, sending codes for it, and the code at sign-in.</summary>
    public static class PhoneCodeLimits
    {
        private static readonly TimeSpan Day = TimeSpan.FromHours(24);

        public static readonly AttemptLimit WrongPerAccount = new AttemptLimit("ConfirmWrongAccount", 5, TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(15));
        public static readonly AttemptLimit WrongPerAccountDay = new AttemptLimit("ConfirmWrongAccountDay", 15, Day);
        public static readonly AttemptLimit WrongPerNumberDay = new AttemptLimit("ConfirmWrongNumberDay", 10, Day);
        public static readonly AttemptLimit WrongOnSiteDay = new AttemptLimit("ConfirmWrongSiteDay", 100, Day);

        public static readonly AttemptLimit SentRecently = new AttemptLimit("ConfirmSentMinute", 1, TimeSpan.FromMinutes(1));
        public static readonly AttemptLimit SentPerAccountDay = new AttemptLimit("ConfirmSentAccountDay", 5, Day);
        public static readonly AttemptLimit SentPerNumberDay = new AttemptLimit("ConfirmSentNumberDay", 5, Day);
        public static readonly AttemptLimit SentOnSiteDay = new AttemptLimit("ConfirmSentSiteDay", 50, Day);

        /// <summary>A sign-in that isn't finished within a day can't be continued, so it never gets more than these.</summary>
        public static readonly AttemptLimit WrongPerSignIn = new AttemptLimit("SignInWrong", 5, Day);

        // The longest pause first: it decides what the user is told

        public static AttemptCount[] WrongCode(string userId, string number)
        {
            return new[] { WrongOnSiteDay.For(""), WrongPerNumberDay.For(number), WrongPerAccountDay.For(userId), WrongPerAccount.For(userId) };
        }

        public static AttemptCount[] Send(string userId, string number)
        {
            return new[] { SentOnSiteDay.For(""), SentPerNumberDay.For(number), SentPerAccountDay.For(userId), SentRecently.For(userId + " " + number) };
        }
    }
}
