using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using FlightJournal.Web.Models.Report;

namespace FlightJournal.Web.Models
{
    /// <summary>One page of the change log, newest change first.</summary>
    public sealed class ChangeLogPage
    {
        public List<FlightVersionHistory> Changes { get; set; }
        public int Skip { get; set; }
        public int Take { get; set; }
        public int? LocationId { get; set; }
        public bool HasOlder { get; set; }
    }

    public static class ChangeLogLoader
    {
        /// <summary>The number of changes on a page, and the most that can be asked for.</summary>
        public const int PageSize = 100;

        /// <summary>
        /// Two queries: first the keys of the changes on the page, then those changes with everything the page shows.
        /// Only the narrow keys are sorted, so the memory used doesn't follow the size of the whole log.
        /// </summary>
        public static ChangeLogPage Load(FlightContext db, ReportClubFilter club, int? locationId, int? skip, int? take)
        {
            var skipRows = Math.Max(skip ?? 0, 0);
            var pageSize = take > 0 ? Math.Min(take.Value, PageSize) : PageSize;
            var takeRows = pageSize + 1; // one extra row tells whether there is an older page

            var versions = db.FlightVersions.AsNoTracking().AsQueryable();
            if (locationId.HasValue)
            {
                var location = locationId.Value;
                versions = versions.Where(v => v.StartedFromId == location || v.LandedOnId == location);
            }

            // FlightId gives changes with the same time a fixed order, so that paging never repeats or skips one
            var keys = ReportDataLoader.WhereClub(versions, club)
                .Select(v => new { v.FlightId, v.Created })
                .OrderByDescending(k => k.Created).ThenByDescending(k => k.FlightId)
                .Skip(() => skipRows).Take(() => takeRows)
                .ToList();
            var shown = keys.Take(pageSize).ToList();

            // Fetch by flight and match the time in memory: the column is datetime, but EF sends datetime2, and SQL Server
            // doesn't see the two as equal for most milliseconds
            var ids = shown.Select(k => k.FlightId).Distinct().ToList();
            var rows = ids.Count == 0
                ? new List<FlightVersionHistory>()
                : db.FlightVersions.AsNoTracking().Where(v => ids.Contains(v.FlightId))
                    .Include("Plane").Include("StartedFrom").Include("LandedOn")
                    .Include("Pilot").Include("PilotBackseat").Include("Betaler")
                    .ToList();
            var byKey = rows.ToDictionary(v => new { v.FlightId, v.Created });

            return new ChangeLogPage
            {
                // In the order of the keys: .NET and SQL Server sort Guids differently
                Changes = shown.Where(k => byKey.ContainsKey(k)).Select(k => byKey[k]).ToList(),
                Skip = skipRows,
                Take = pageSize,
                LocationId = locationId,
                HasOlder = keys.Count > pageSize
            };
        }
    }
}
