using System;
using System.Data.Entity;
using System.Data.Entity.Infrastructure.Interception;
using System.IO;
using System.Linq;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity.EntityFramework;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SyntheticReportData = FlightJournal.Tests.Integration.ReportLoadTest.SyntheticReportData;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// The managers and editors overview, read from the LocalDB development databases. Every test works inside one
    /// transaction per database, and both are rolled back.
    /// </summary>
    [TestClass]
    public class ClubRoleOverviewLoadTest
    {
        private readonly string _tag = Guid.NewGuid().ToString("N").Substring(0, 8);
        private ApplicationDbContext _accounts;
        private FlightContext _flights;
        private DbContextTransaction _accountsTransaction;
        private DbContextTransaction _flightsTransaction;
        private SqlCommandCounter _counter;
        private SyntheticReportData _data;
        private int _added;

        [ClassInitialize]
        public static void ClassInitialize(TestContext context)
        {
            // Same databases as the RouteFilters tests
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);
            // Run migrations and seeding outside any test transaction
            using (var db = new FlightContext())
                db.Database.Initialize(false);
            using (var db = new ApplicationDbContext())
                db.Database.Initialize(false);
        }

        [TestInitialize]
        public void TestInitialize()
        {
            _accounts = new ApplicationDbContext();
            _flights = new FlightContext();
            _accountsTransaction = _accounts.Database.BeginTransaction();
            _flightsTransaction = _flights.Database.BeginTransaction();
            _data = SyntheticReportData.Create(_flights);
            _counter = new SqlCommandCounter();
            DbInterception.Add(_counter);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            DbInterception.Remove(_counter);
            _accountsTransaction.Dispose(); // never committed: rolls back
            _flightsTransaction.Dispose();
            _accounts.Dispose();
            _flights.Dispose();
        }

        private string RoleId(string name)
        {
            var role = _accounts.Roles.SingleOrDefault(r => r.Name == name);
            if (role == null)
            {
                role = _accounts.Roles.Add(new IdentityRole(name));
                _accounts.SaveChanges();
            }
            return role.Id;
        }

        private ApplicationUser AddAccount(Pilot pilot, params string[] roles)
        {
            var address = "test" + _added++ + "-" + _tag + "@example.com";
            var user = new ApplicationUser
            {
                UserName = address, Email = address, EmailConfirmed = true, PasswordHash = "test",
                BoundToPilotId = pilot?.PilotId.ToString(), LastLogonTimeStamp = new DateTime(2020, 1, 2, 3, 4, 5)
            };
            foreach (var role in roles)
                user.Roles.Add(new IdentityUserRole { RoleId = RoleId(role), UserId = user.Id });
            _accounts.Users.Add(user);
            return user;
        }

        private ClubRoleOverview Load()
        {
            _accounts.SaveChanges();
            foreach (var entry in _accounts.ChangeTracker.Entries().ToList())
                entry.State = EntityState.Detached;
            _counter.Reset();
            return ClubRoleOverview.Load(_accounts, _flights, DateTime.Now);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Load_ReadsRolesPilotAndClub()
        {
            var both = AddAccount(_data.HomePilot, "Manager", "Editor");
            var editor = AddAccount(_data.AwayPilot, "Editor");
            var unlinked = AddAccount(null, "Manager");
            var pilot = AddAccount(_data.HomePilot2);
            var administrator = AddAccount(_data.HomePilot3, "Administrator");

            var rows = Load().Rows.ToDictionary(r => r.Account.Id);

            Assert.IsTrue(rows[both.Id].Account.IsManager && rows[both.Id].Account.IsEditor);
            Assert.AreEqual(_data.HomePilot.Name, rows[both.Id].Pilot.Name);
            Assert.AreEqual(_data.HomeClub.ShortName, rows[both.Id].Pilot.ClubShortName);
            Assert.AreEqual(both.LastLogonTimeStamp, rows[both.Id].Account.LastLogon);
            Assert.IsTrue(rows[both.Id].Account.HasPassword);
            Assert.IsFalse(rows[both.Id].Account.HasExternalLogin);
            Assert.IsTrue(!rows[editor.Id].Account.IsManager && rows[editor.Id].Account.IsEditor);
            Assert.AreEqual(ClubRoleStatus.NoPilot, rows[unlinked.Id].Status);
            Assert.IsFalse(rows.ContainsKey(pilot.Id));
            Assert.IsFalse(rows.ContainsKey(administrator.Id));
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Load_ClubsWithoutManager()
        {
            _data.HomeClub.Visible = true;
            _data.AwayClub.Visible = true;
            _flights.SaveChanges();
            AddAccount(_data.HomePilot, "Manager");
            AddAccount(_data.AwayPilot, "Editor");

            var clubs = Load().ClubsWithoutManager.Select(c => c.ClubId).ToList();

            CollectionAssert.DoesNotContain(clubs, _data.HomeClub.ClubId);
            CollectionAssert.Contains(clubs, _data.AwayClub.ClubId);
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Load_NumberOfQueriesDoesNotGrowWithTheAccounts()
        {
            AddAccount(_data.HomePilot, "Manager");
            Load();
            var few = _counter.Count;

            var pilots = new[] { _data.HomePilot, _data.HomePilot2, _data.HomePilot3, _data.AwayPilot, _data.AwayPilot2 };
            for (var i = 0; i < 30; i++)
                AddAccount(pilots[i % pilots.Length], "Manager", "Editor");
            var overview = Load();
            var shown = overview.Rows.Select(r => r.Account.Email + r.Pilot?.Name + r.Pilot?.ClubShortName + r.Status)
                .Concat(overview.ClubsWithoutManager.Select(c => c.ShortName + c.Name)).ToList();

            Assert.IsTrue(shown.Count > 30);
            Assert.AreEqual(few, _counter.Count, string.Join("\n---\n", _counter.Commands));
            Assert.IsTrue(few <= 4, "Queries: " + few);
        }
    }
}
