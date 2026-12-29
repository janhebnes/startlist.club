using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Models
{
    [TestClass]
    public class AttemptLimiterTest
    {
        private DateTime _now = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        private readonly List<string> _reported = new List<string>();
        private AttemptLimiter _limiter;

        [TestInitialize]
        public void TestInitialize()
        {
            _limiter = new AttemptLimiter(() => _now, _reported.Add);
        }

        private bool Begin(params AttemptCount[] counts)
        {
            return _limiter.TryBegin(out _, counts) != null;
        }

        private static IEnumerable<AttemptLimit> Limits => new[]
        {
            PhoneCodeLimits.WrongPerAccount, PhoneCodeLimits.WrongPerAccountDay, PhoneCodeLimits.WrongPerNumberDay, PhoneCodeLimits.WrongOnSiteDay,
            PhoneCodeLimits.SentRecently, PhoneCodeLimits.SentPerAccountDay, PhoneCodeLimits.SentPerNumberDay, PhoneCodeLimits.SentOnSiteDay,
            PhoneCodeLimits.WrongPerSignIn
        };

        [TestMethod]
        public void The_limits()
        {
            Assert.AreEqual("5/15, 15/1440, 10/1440, 100/1440, 1/1, 5/1440, 5/1440, 50/1440, 5/1440",
                string.Join(", ", Limits.Select(l => l.Allowed + "/" + l.Window.TotalMinutes)));
        }

        [TestMethod]
        public void Each_limit_allows_exactly_its_number_and_opens_on_time()
        {
            foreach (var limit in Limits)
            {
                var count = limit.For("a");
                for (var i = 0; i < limit.Allowed; i++)
                {
                    Assert.IsNull(_limiter.Blocking(count), limit.Kind + " before " + i);
                    Assert.IsTrue(Begin(count), limit.Kind + " attempt " + i);
                }
                Assert.AreSame(limit, _limiter.Blocking(count), limit.Kind);
                Assert.IsNull(_limiter.TryBegin(out var blocking, count), limit.Kind);
                Assert.AreSame(limit, blocking);
                Assert.IsTrue(Begin(limit.For("b")), limit.Kind + " another key");

                _now += limit.Window - TimeSpan.FromSeconds(1);
                Assert.IsFalse(Begin(count), limit.Kind + " just before the end");
                _now += TimeSpan.FromSeconds(1);
                Assert.IsTrue(Begin(count), limit.Kind + " at the end");
            }
        }

        [TestMethod]
        public void The_pause_counts_from_the_last_attempt()
        {
            var count = PhoneCodeLimits.WrongPerAccount.For("a");
            for (var i = 0; i < 5; i++)
            {
                Assert.IsTrue(Begin(count));
                _now += TimeSpan.FromMinutes(3);
            }
            // The fifth was three minutes ago, the first fifteen
            _now += TimeSpan.FromMinutes(12) - TimeSpan.FromSeconds(1);
            Assert.IsFalse(Begin(count));
            _now += TimeSpan.FromSeconds(1);
            for (var i = 0; i < 5; i++)
                Assert.IsTrue(Begin(count), "All five again after the pause: " + i);
            Assert.IsFalse(Begin(count));
        }

        [TestMethod]
        public void Slow_attempts_are_stopped_by_the_limit_per_day()
        {
            var counts = PhoneCodeLimits.WrongCode("a", "+4500000001");
            var otherNumber = 0;
            var allowed = 0;
            for (var minutes = 0; minutes < 23 * 60; minutes += 5)
            {
                if (Begin(PhoneCodeLimits.WrongCode("a", "+45000000" + otherNumber++)))
                    allowed++;
                _now += TimeSpan.FromMinutes(5);
            }
            Assert.AreEqual(15, allowed);
            Assert.AreSame(PhoneCodeLimits.WrongPerAccountDay, _limiter.Blocking(counts));
        }

        [TestMethod]
        public void A_refused_attempt_is_not_counted_anywhere()
        {
            var full = PhoneCodeLimits.SentRecently.For("a");
            var other = PhoneCodeLimits.SentPerAccountDay.For("a");
            Assert.IsTrue(Begin(full));
            for (var i = 0; i < 10; i++)
                Assert.IsFalse(Begin(other, full));

            for (var i = 0; i < 5; i++)
                Assert.IsTrue(Begin(other), "attempt " + i);
        }

        [TestMethod]
        public void Giving_back_returns_one_attempt_and_clears_nothing()
        {
            var count = PhoneCodeLimits.WrongPerAccount.For("a");
            for (var i = 0; i < 4; i++)
                Assert.IsTrue(Begin(count));
            var right = _limiter.TryBegin(out _, count);
            Assert.IsNotNull(right);
            Assert.IsFalse(Begin(count));

            _limiter.GiveBack(right);
            _limiter.GiveBack(right);

            Assert.IsTrue(Begin(count), "The fifth");
            Assert.IsFalse(Begin(count), "Only one was given back");
        }

        [TestMethod]
        public void Parallel_attempts_get_exactly_the_allowed_number()
        {
            var counts = PhoneCodeLimits.WrongCode("a", "+4500000001");
            var allowed = 0;
            using (var start = new ManualResetEventSlim())
            {
                var calls = Enumerable.Range(0, 50).Select(i => Task.Factory.StartNew(() =>
                {
                    start.Wait();
                    if (Begin(counts))
                        Interlocked.Increment(ref allowed);
                }, TaskCreationOptions.LongRunning)).ToArray();
                start.Set();
                Task.WaitAll(calls);
            }
            Assert.AreEqual(5, allowed);
        }

        [TestMethod]
        public void Old_counts_are_removed()
        {
            for (var i = 0; i < 20; i++)
                Assert.IsTrue(Begin(PhoneCodeLimits.WrongPerSignIn.For("sign-in " + i)));
            Assert.AreEqual(20, _limiter.StoredCounts);

            _now += TimeSpan.FromHours(25);
            Begin(PhoneCodeLimits.WrongPerSignIn.For("another"));

            Assert.AreEqual(1, _limiter.StoredCounts);
        }

        [TestMethod]
        public void A_reached_limit_is_reported_once_and_only_by_its_kind()
        {
            var count = PhoneCodeLimits.SentRecently.For("secret key");
            Assert.IsTrue(Begin(count));
            for (var i = 0; i < 3; i++)
                Assert.IsFalse(Begin(count));
            Assert.AreEqual("ConfirmSentMinute", string.Join(", ", _reported));

            _now += TimeSpan.FromMinutes(1);
            Assert.IsTrue(Begin(count));
            Assert.IsFalse(Begin(count));
            Assert.AreEqual("ConfirmSentMinute, ConfirmSentMinute", string.Join(", ", _reported), "Again after it has been open");
        }
    }
}
