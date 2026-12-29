using System;
using System.IO;
using System.Linq;
using FlightJournal.Web.Controllers;
using FlightJournal.Web.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// Saving a club against the LocalDB development database. The controller opens its own connection, so the tests save
    /// tagged synthetic rows and delete them again in TestCleanup.
    /// </summary>
    [TestClass]
    public class ClubEditTest
    {
        private static readonly DateTime Created = new DateTime(2000, 1, 1);

        private string _tag;
        private int _clubId;
        private int _locationId;

        [ClassInitialize]
        public static void ClassInitialize(TestContext context)
        {
            // Same database as the other integration tests
            var folder = Directory.GetDirectoryRoot(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..\\..\\..\\FlightJournal.Web\\App_Data"));
            AppDomain.CurrentDomain.SetData("DataDirectory", folder);
            using (var db = new FlightContext())
                db.Database.Initialize(false);
        }

        [TestCleanup]
        public void TestCleanup()
        {
            using (var db = new FlightContext())
            {
                db.Clubs.RemoveRange(db.Clubs.Where(c => c.ClubId == _clubId));
                db.SaveChanges();
                db.Locations.RemoveRange(db.Locations.Where(l => l.LocationId == _locationId));
                db.SaveChanges();
            }
        }

        private void AddClub(bool setting)
        {
            _tag = Guid.NewGuid().ToString("N").Substring(0, 12);
            using (var db = new FlightContext())
            {
                var location = db.Locations.Add(new Location
                {
                    Name = "Test " + _tag, ICAO = "XXXX",
                    CreatedTimestamp = Created, LastUpdatedTimestamp = Created, CreatedBy = "test", LastUpdatedBy = "test"
                });
                db.SaveChanges();
                _locationId = location.LocationId;
                var club = db.Clubs.Add(new Club
                {
                    ShortName = "T" + _tag, Name = "Test club " + _tag, LocationId = _locationId, MaskPilotIdentityIfUserIsNotLoggedIn = setting
                });
                db.SaveChanges();
                _clubId = club.ClubId;
            }
        }

        [TestMethod]
        [TestCategory("Integration")]
        public void Saving_a_club_keeps_the_stored_setting_that_is_no_longer_on_the_page()
        {
            foreach (var stored in new[] { true, false })
            {
                AddClub(stored);
                using (var controller = new ClubController())
                    controller.Edit(new Club
                    {
                        ClubId = _clubId, ShortName = "T" + _tag, Name = "New name " + _tag, LocationId = _locationId, Visible = true,
                        MaskPilotIdentityIfUserIsNotLoggedIn = !stored
                    });

                using (var db = new FlightContext())
                {
                    var club = db.Clubs.Single(c => c.ClubId == _clubId);
                    Assert.AreEqual("New name " + _tag, club.Name);
                    Assert.IsTrue(club.Visible);
                    Assert.AreEqual(stored, club.MaskPilotIdentityIfUserIsNotLoggedIn);
                }
                TestCleanup();
            }
        }
    }
}
