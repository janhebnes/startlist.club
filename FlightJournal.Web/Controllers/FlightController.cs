using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Web.Mvc;
using FlightJournal.Web.Extensions;
using FlightJournal.Web.Filters;
using FlightJournal.Web.Hubs;
using FlightJournal.Web.Models;
using Microsoft.Ajax.Utilities;
using Microsoft.ApplicationInsights;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Log4NetAppender;

namespace FlightJournal.Web.Controllers
{
    public class FlightController : Controller
    {
        /// <summary>
        /// The Db context for the class
        /// </summary>
        private FlightContext db = new FlightContext();
        private TelemetryClient telemetryClient = new TelemetryClient();

        [FlightListAccess]
        public ViewResult Index(int? skip, int? take, int? locationid)
        {
            int skipRecords = skip.HasValue ? skip.Value : 0;
            int takeRecords = take.HasValue ? take.Value : 60;

            ViewBag.Skip = skipRecords;
            ViewBag.Take = takeRecords;
            ViewBag.LocationId = locationid.HasValue ? locationid.Value : 0;
            ViewBag.FilterLocationId = new SelectList(this.db.Locations, "LocationId", "Name", ViewBag.LocationId);

            // Custom inline Club filtering for allowing maximum performance
            // A copy of the logic in Flight.IsCurrent(Flight arg) 
            var flights = this.db.Flights
                .Where(s => !locationid.HasValue || (s.LandedOn.LocationId == locationid.Value || s.StartedFrom.LocationId == locationid.Value))
                .Include("Plane").Include("StartedFrom").Include("LandedOn").Include("Pilot").Include("PilotBackseat").Include("Betaler")
                .Where(f => ClubController.CurrentClub.ShortName == null
                    || f.StartedFromId == ClubController.CurrentClub.LocationId
                    || f.LandedOnId == ClubController.CurrentClub.LocationId
                    || (f.Pilot != null && f.Pilot.ClubId == ClubController.CurrentClub.ClubId)
                    || (f.PilotBackseat != null && f.PilotBackseat.ClubId == ClubController.CurrentClub.ClubId)
                    || (f.Betaler != null && f.Betaler.ClubId == ClubController.CurrentClub.ClubId))
                .OrderByDescending(s => s.Date).ThenByDescending(s => s.Departure ?? DateTime.Now)
                .Skip(() => skipRecords)
                .Take(() => takeRecords);
            
            return View(flights);
        }

        // POST: /Flight/History
        [FlightListAccess(SignedOut = SignedOutVisitor.SignIn)]
        public ViewResult History(int? skip, int? take, int? locationid)
        {
            ViewBag.Skip = skip.HasValue ? skip.Value : 0;
            ViewBag.Take = take.HasValue ? take.Value : 100;
            ViewBag.LocationId = locationid.HasValue ? locationid.Value : 0;
            ViewBag.FilterLocationId = new SelectList(this.db.Locations, "LocationId", "Name", ViewBag.LocationId);

            // Custom inline Club filtering for allowing maximum performance
            // A copy of the logic in Flight.IsCurrent(Flight arg) 
            var flightshistory =
                this.db.FlightVersions.Where(s => !locationid.HasValue || (s.LandedOn.LocationId == locationid.Value || s.StartedFrom.LocationId == locationid.Value))
                        .Include("Plane").Include("StartedFrom").Include("LandedOn").Include("Pilot").Include("PilotBackseat").Include("Betaler")
                .Where(f => ClubController.CurrentClub.ShortName == null
                    || f.StartedFromId == ClubController.CurrentClub.LocationId
                    || f.LandedOnId == ClubController.CurrentClub.LocationId
                    || (f.Pilot != null && f.Pilot.ClubId == ClubController.CurrentClub.ClubId)
                    || (f.PilotBackseat != null && f.PilotBackseat.ClubId == ClubController.CurrentClub.ClubId)
                    || (f.Betaler != null && f.Betaler.ClubId == ClubController.CurrentClub.ClubId))
                 .OrderByDescending(s => s.Created).Skip((skip.HasValue ? skip.Value : 0)).Take((take.HasValue ? take.Value : 100));

            return View(flightshistory);
        }

        [FlightListAccess]
        public ViewResult Grid(DateTime? date, int? locationid)
        {
            ViewBag.Date = date.HasValue ? date.Value : DateTime.Today;
            ViewBag.LocationId = locationid.HasValue ? locationid.Value : ClubController.CurrentClub.LocationId;
            ViewBag.FilterLocationId = new SelectList(this.db.Locations, "LocationId", "Name", ViewBag.LocationId);

            var flightsToday = this.db.Flights.Where(s => (!locationid.HasValue || (s.LandedOn.LocationId == locationid.Value || s.StartedFrom.LocationId == locationid.Value)) && (date.HasValue ? s.Date == date : s.Date == DateTime.Today))
                .Include("Plane").Include("StartedFrom").Include("LandedOn").Include("Pilot").Include("PilotBackseat").Include("Betaler").Include("StartType")
                .OrderByDescending(s => s.Date).ThenByDescending(s => s.Departure ?? DateTime.Now)
                .ToList()
                .Where(f=>f.IsCurrent())
                .ToList();

            var pilotsFlyingToday = flightsToday.Select(f => f.Pilot).DistinctBy(p=>p.PilotId).ToList();

            var trainingBarometersByPilot =
                    pilotsFlyingToday
                        .Select(p => new{p.PilotId, baro=LogbookController.GetTrainingBarometer(LogbookController.GetBarometerRelevantFlightsForPilot(db, p.PilotId, p.IsInstructor))})
                        .ToDictionary(x=>x.PilotId, x=>x.baro)
                ;

            return View(new GridViewModel(flightsToday, trainingBarometersByPilot));
        }

        [FlightListAccess]
        public ViewResult Date(DateTime date)
        {
            var flights = this.db.Flights.Where(s => s.Date == date).OrderByDescending(s => s.Departure).ToList().Where(f => f.IsCurrent());
            return View("index", flights);
        }

        [FlightListAccess(SignedOut = SignedOutVisitor.SignIn)]
        public ViewResult Details(Guid id)
        {
            Flight flight = this.db.Flights.Where(f => f.FlightId == id).Include("Plane").Include("StartedFrom").Include("LandedOn").Include("Pilot").Include("PilotBackseat").Include("Betaler").Include("StartType").FirstOrDefault();
            ViewBag.FlightId = id;
            ViewBag.ChangeHistory = this.GetChangeHistory(id);
            return View(flight);
        }

        [FlightListAccess(SignedOut = SignedOutVisitor.SignIn)]
        public ViewResult ChangeHistory(Guid id)
        {
            ViewBag.FlightId = id;
            return View("_changeHistory", this.GetChangeHistory(id));
        }

        private IEnumerable<FlightVersionHistory> GetChangeHistory(Guid id)
        {
            return this.db.FlightVersions.Where(s => s.FlightId == id)
                .Include("Plane").Include("StartedFrom").Include("LandedOn").Include("Pilot").Include("PilotBackseat").Include("Betaler").Include("StartType")
                .OrderByDescending(s => s.Created);
        }

        /// <summary>
        /// Set the landing time to actual time.
        /// </summary>
        /// <param name="id">Flight Id for the flight not having the landing set</param>
        /// <param name="offSet">Minutes to offset the time</param>
        /// <returns>Action link</returns>
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Land(Guid id, int? offSet)
        {
            using (telemetryClient.StartOperation<RequestTelemetry>("Land"))
            {
                Flight flight = this.db.Flights.Find(id);
                if (flight != null && !FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                    return EditDenied("Land");

                if ((flight != null) && (flight.Landing == null))
                {
                    flight.Landing = DateTime.Now.AddMinutes(-1 * offSet.GetValueOrDefault(0));
                    flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                    this.db.Entry(flight).State = EntityState.Modified;
                    this.db.SaveChanges();
                    FlightsHub.NotifyFlightLanded(flight.FlightId, Guid.Empty);
                }
            }
            return RedirectToAction("Grid");
        }

        /// <summary>
        /// Set the departure time to actual time.
        /// </summary>
        /// <param name="id">Flight Id for the flight not having the landing set</param>
        /// /// <param name="offSet">Minutes to offset the time</param>
        /// <returns>Action link</returns>
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Depart(Guid id, int? offSet)
        {
            using (telemetryClient.StartOperation<RequestTelemetry>("Depart"))
            {
                Flight flight = this.db.Flights.Find(id);
                if (flight != null && !FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                    return EditDenied("Depart");

                if ((flight != null) && (flight.Landing == null))
                {
                    flight.Departure = DateTime.Now.AddMinutes(-1 * offSet.GetValueOrDefault(0));
                    flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                    this.db.Entry(flight).State = EntityState.Modified;
                    this.db.SaveChanges();
                    FlightsHub.NotifyFlightStarted(flight.FlightId, Guid.Empty);
                }
            }
            return RedirectToAction("Grid");
        }

        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Clone(Guid id)
        {
            Flight originalFlight = this.db.Flights.Find(id);
            var flight = new Flight
            {
                Date = originalFlight.Date,
                PlaneId = originalFlight.PlaneId,
                PilotId = originalFlight.PilotId,
                PilotBackseatId = originalFlight.PilotBackseatId,
                BetalerId = originalFlight.BetalerId,
                StartTypeId = originalFlight.StartTypeId,
                StartedFromId = originalFlight.StartedFromId,
                LandedOnId = originalFlight.LandedOnId
            };
            this.PopulateViewBag(flight);
            return View("Create", flight);
        }

        //
        // POST: /Flight/Create
        [HttpGet]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Duplicate(Guid id)
        {
            Flight originalFlight = this.db.Flights.Find(id);
            var flight = new Flight
            {
                Date = originalFlight.Date,
                PlaneId = originalFlight.PlaneId,
                PilotId = originalFlight.PilotId,
                PilotBackseatId = originalFlight.PilotBackseatId,
                BetalerId = originalFlight.BetalerId,
                StartTypeId = originalFlight.StartTypeId,
                StartedFromId = originalFlight.StartedFromId,
                LandedOnId = originalFlight.LandedOnId
            };
    
            // Create base flight information fields
            flight.FlightId = Guid.NewGuid();
            flight.LastUpdated = DateTime.Now;
            flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
            this.db.Flights.Add(flight);
            this.db.SaveChanges();

            FlightsHub.NotifyFlightAdded(flight.FlightId, Guid.Empty, GetLocationsAffectedByFlight(flight));

            return RedirectToAction("Grid");
        }

        //
        // POST: /Flight/Create
        [HttpPost]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Clone(Flight flight)
        {
            return Create(flight);
        }

        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Create()
        {
            var flight = new Flight
                {
                    Date = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day)
                };

            int val;
            if (this.Request.Cookies != null)
            {
                if (this.Request.Cookies["StartTypeId"] != null && Int32.TryParse(this.Request.Cookies["StartTypeId"].Value, out val))
                {
                    flight.StartTypeId = val;
                }
                int val2;
                if (this.Request.Cookies["StartedFromId"] != null && Int32.TryParse(Request.Cookies["StartedFromId"].Value, out val2))
                {
                    flight.StartedFromId = val2;
                }
                int val3;
                if (this.Request.Cookies["LandedOnId"] != null && Int32.TryParse(Request.Cookies["LandedOnId"].Value, out val3))
                {
                    flight.LandedOnId = val3;
                }
            }
            this.PopulateViewBag(flight);
            return View(flight);
        }

        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult SetComment(Guid id, string comment)
        {
            Flight flight = this.db.Flights.Find(id);
            if (flight == null)
                return HttpNotFound();

            if (!FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                return EditDenied("SetComment");

            using (telemetryClient.StartOperation<RequestTelemetry>("SetComment"))
            {
                flight.Description = comment;
                flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                this.db.SaveChanges();
            }
            FlightsHub.NotifyFlightChanged(flight.FlightId, Guid.Empty);

            return RedirectToAction("Grid");
        }

        internal ActionResult EditDenied(string action)
        {
            // Count-only signal; never attach user or flight identifiers
            telemetryClient.TrackEvent("FlightEditDenied",
                new Dictionary<string, string> { { "Action", action } });
            return RedirectToAction("Restricted", "Error", new { message = FlightEditPolicy.DeniedMessage });
        }

        //
        // POST: /Flight/Create
        [HttpPost]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Create(Flight flight)
        {
            if (ModelState.IsValid)
            {
                // Remember base information in cookies
                Response.Cookies["StartTypeId"].Value = flight.StartTypeId.ToString();
                Response.Cookies["StartTypeId"].Expires = DateTime.Now.AddDays(31);
                Response.Cookies["StartedFromId"].Value = flight.StartedFromId.ToString();
                Response.Cookies["StartedFromId"].Expires = DateTime.Now.AddDays(31);
                if (flight.LandedOnId != null)
                {
                    Response.Cookies["LandedOnId"].Value = flight.LandedOnId.Value.ToString();
                    Response.Cookies["LandedOnId"].Expires = DateTime.Now.AddDays(31);
                }
                
                // Create base flight information fields
                flight.FlightId = Guid.NewGuid();
                flight.LastUpdated = DateTime.Now;
                flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                this.db.Flights.Add(flight);
                this.db.SaveChanges();

                FlightsHub.NotifyFlightAdded(flight.FlightId, Guid.Empty, GetLocationsAffectedByFlight(flight));

                return RedirectToAction("Grid");
            }
            this.PopulateViewBag(flight);
            return View(flight);
        }

        //
        // GET: /Flight/Edit/5
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Edit(Guid? id, string? referrer)
        {
            if(!id.HasValue)
                return RedirectToAction("Grid");

            Flight flight = this.db.Flights.Find(id);
            if (flight == null)
                return HttpNotFound();

            if (!FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                return EditDenied("Edit");

            ViewBag.FlightId = id.Value;
            ViewBag.ChangeHistory = this.GetChangeHistory(id.Value);
            this.PopulateViewBag(flight);
            if (referrer != null && Uri.TryCreate(referrer, UriKind.RelativeOrAbsolute, out var uri))
                ViewBag.UrlReferrer = uri.ToString();
            return View(flight);
        }

        //
        // POST: /Default1/Edit/5
        [HttpPost]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Edit(Flight flight)
        {
            // Authorize against the stored date, never the posted one
            var storedDate = this.db.Flights
                .Where(f => f.FlightId == flight.FlightId)
                .Select(f => (DateTime?)f.Date)
                .SingleOrDefault();
            if (storedDate == null)
                return HttpNotFound();

            if (!FlightEditPolicy.CanEdit(storedDate.Value, User.IsEditor(), DateTime.Now))
                return EditDenied("Edit");

            if (ModelState.IsValid)
            {
                using (telemetryClient.StartOperation<RequestTelemetry>("EditFlight"))
                {
                    this.db.Entry(flight).State = EntityState.Modified;
                    flight.LastUpdated = DateTime.Now;
                    flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                    this.db.SaveChanges();
                }
                FlightsHub.NotifyFlightChanged(flight.FlightId, Guid.Empty);

                ViewBag.UrlReferrer = ResolveUrlReferrer();
                return RedirectPermanent(ViewBag.UrlReferrer);
                //return RedirectToAction("Grid");
            }
            ViewBag.ChangeHistory = this.GetChangeHistory(flight.FlightId);
            ViewBag.FlightId = flight.FlightId;
            this.PopulateViewBag(flight);
            return View(flight);
        }

        // GET: /Flight/Delete/5
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Disable(Guid id)
        {
            Flight flight = this.db.Flights.Find(id);
            if (flight != null && !FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                return EditDenied("Disable");

            if (flight != null)
                ViewBag.ChangeHistory = this.GetChangeHistory(flight.FlightId);

            ViewBag.UrlReferrer = ResolveUrlReferrer();

            return View(flight);
        }

        private string ResolveUrlReferrer()
        {
            var key = "UrlReferrer";
            if (Request.Form[key] != null)
                return Request.Form[key];

            if (Request.QueryString[key] != null)
                return Request.QueryString[key];

            if (Request.UrlReferrer != null && Request.Url != Request.UrlReferrer)
                return Request.UrlReferrer.ToString();

            return "javascript:window.history.back();"; // this works oddly...
        }

        //
        // POST: /Flight/Delete/5
        [HttpPost]
        [ActionName("Disable")]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult DisableConfirmed(Guid id)
        {
            Flight flight = this.db.Flights.Find(id);
            if (flight != null && !FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                return EditDenied("Disable");

            if (flight != null)
            {
                this.db.Entry(flight).State = EntityState.Modified;
                flight.Deleted = DateTime.Now;
                flight.LastUpdated = DateTime.Now;
                flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                this.db.SaveChanges();

                FlightsHub.NotifyFlightChanged(flight.FlightId, Guid.Empty);
            }
            ViewBag.UrlReferrer = ResolveUrlReferrer();
            return RedirectPermanent(ViewBag.UrlReferrer); // ??
            //return RedirectToAction("Edit", new { id = id });
        }

        //
        // POST: /Flight/Delete/5
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Enable(Guid id)
        {
            Flight flight = this.db.Flights.Find(id);
            if (flight != null && !FlightEditPolicy.CanEdit(flight.Date, User.IsEditor(), DateTime.Now))
                return EditDenied("Enable");

            if (flight != null)
            {
                this.db.Entry(flight).State = EntityState.Modified;
                flight.Deleted = null;
                flight.LastUpdated = DateTime.Now;
                flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext);
                this.db.SaveChanges();

                FlightsHub.NotifyFlightChanged(flight.FlightId, Guid.Empty);
            }
            ViewBag.UrlReferrer = ResolveUrlReferrer();
            return RedirectPermanent(ViewBag.UrlReferrer); // ??
            //return RedirectToAction("Edit", new { id = id});
        }
        
        // GET: /Flight/Delete/5
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult Delete(Guid id)
        {
            if ((!User.IsAdministrator() &&
                 !User.IsManager()))
            {
                return null;
            }

            Flight flight = this.db.Flights.Find(id);
            if (flight != null)
                ViewBag.ChangeHistory = this.GetChangeHistory(flight.FlightId);

            return View(flight);
        }

        //
        // POST: /Flight/Delete/5
        [HttpPost]
        [ActionName("Delete")]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public ActionResult DeleteConfirmed(Guid id)
        {
            if (!User.IsEditor())
            {
                return null;
            }

            Flight flight = this.db.Flights.Find(id);
            flight.LastUpdatedBy = MemberAccess.ChangedBy(HttpContext); // for the change log, which outlives the flight
            this.db.Flights.Remove(flight);
            this.db.SaveChanges();

            FlightsHub.NotifyFlightChanged(flight.FlightId, Guid.Empty);
            return RedirectToAction("Index");
        }


        [HttpGet]
        [FlightListAccess(ToChange = true, SignedOut = SignedOutVisitor.SignIn)]
        public JsonResult GetLastLandingTachoForPlane(int planeId)
        {
            var lastTacho = this.db.Flights.Where(f => f.PlaneId == planeId && f.TachoLanding.HasValue)
                .OrderByDescending(f => f.Date).Select(f => f.TachoLanding).FirstOrDefault();

            return Json( new
            {
                HasTacho=lastTacho.HasValue, 
                TachoDeparture=lastTacho ?? 0
            }, JsonRequestBehavior.AllowGet);
        }

        protected override void Dispose(bool disposing)
        {
            this.db.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>
        /// Default ViewBag information for populating Flight select lists
        /// </summary>
        /// <param name="flight">The flight that is context to the dropdown lists</param>
        private void PopulateViewBag(Flight flight)
        {
            //this.ViewBag.PlaneId = new SelectList(this.db.Planes.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).OrderBy(p => p.CompetitionId), "PlaneId", "RenderName", (flight == null) ? (object)null : flight.PlaneId);
            var planeList = new List<ExtendedSelectListItem>();
            foreach (var plane in this.db.Planes.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).OrderBy(p => p.CompetitionId))
            {
                string planeRegistration = plane.Registration;
                if (planeRegistration.Length == 3)
                    planeRegistration = "OY-" + planeRegistration; 

                planeList.Add(
                    new ExtendedSelectListItem()
                    {
                        Value = plane.PlaneId.ToString(),
                        Text = plane.RenderName,
                        Selected = (flight != null && flight.PlaneId == plane.PlaneId),
                        htmlAttributes = new {
                            data_registration = planeRegistration,
                            data_competitionid = plane.CompetitionId,
                            data_seats = plane.Seats,
                            data_engine = plane.Engines,
                            data_defaultStartType = (plane.DefaultStartType==null)?1:plane.DefaultStartType.StartTypeId } });
            }
            this.ViewBag.PlaneId = planeList;
            this.ViewBag.StartedFromId = new SelectList(this.db.Locations.OrderBy(p => p.Name), "LocationId", "Name", (flight == null) ? (object)null : flight.StartedFromId);
            this.ViewBag.LandedOnId = new SelectList(this.db.Locations.OrderBy(p => p.Name), "LocationId", "Name", (flight == null) ? (object)null : flight.LandedOnId);    

            if (Request.IsClub())
            {
                var clubid = Request.Club().ClubId;
                this.ViewBag.BetalerId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().Where(p => p.ClubId == clubid).OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.BetalerId);
                this.ViewBag.PilotId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().Where(p => p.ClubId == clubid).OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.PilotId);
                this.ViewBag.PilotBackseatId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().Where(p => p.ClubId == clubid).OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.PilotBackseatId);
                this.ViewBag.StartTypeId = new SelectList(this.db.StartTypes.ToList().Where(p => p.ClubId == null || p.ClubId == clubid).OrderBy(p => p.LocalizedDisplayName), "StartTypeId", "LocalizedDisplayName", (flight == null) ? (object)null : flight.StartTypeId);
            }
            else
            {
                this.ViewBag.BetalerId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.BetalerId);
                this.ViewBag.PilotId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.PilotId);
                this.ViewBag.PilotBackseatId = new SelectList(this.db.Pilots.Where(p => !p.ExitDate.HasValue || p.ExitDate.Value > DateTime.Today).ToList().OrderBy(p => p.Name), "PilotId", "RenderName", (flight == null) ? (object)null : flight.PilotBackseatId);
                this.ViewBag.StartTypeId = new SelectList(this.db.StartTypes.ToList().Where(p => p.ClubId == null).OrderBy(p => p.LocalizedDisplayName), "StartTypeId", "LocalizedDisplayName", (flight == null) ? (object)null : flight.StartTypeId);
            }

            // TODO: Add any pilotid or starttypeid that is actually present in the flight but not present in the selectlist !
            //if (this.ViewBag.BetalerId.() flight.BetalerId 

            // Add request context for keeping the back button alive
            ViewBag.UrlReferrer = ResolveUrlReferrer();
        }

        internal IEnumerable<int> GetLocationsAffectedByFlight(Flight flight)
        {
            var payerClubLocationId = db.Pilots.SingleOrDefault(p => p.PilotId == flight.BetalerId)?.Club?.LocationId ?? 0;
            var pilotClubLocationId = db.Pilots.SingleOrDefault(p => p.PilotId == flight.PilotId)?.Club?.LocationId ?? 0;
            var backSeatPilotClubLocationId = flight.PilotBackseatId.HasValue ? db.Pilots.SingleOrDefault(p => p.PilotId == flight.PilotBackseatId.Value)?.Club?.LocationId ?? 0 : 0;
            var affectedLocations = new[] { ClubController.CurrentClub.LocationId, flight.StartedFromId, flight.LandedOnId ?? 0, pilotClubLocationId, backSeatPilotClubLocationId, payerClubLocationId }.Distinct();
            return affectedLocations;
        }
    }
}