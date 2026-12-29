using System;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Tests.Models;
using FlightJournal.Web.Controllers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightJournal.Tests.Filters
{
    /// <summary>After signing out on a shared device, the back button must not show the page a member saw.</summary>
    [TestClass]
    public class NoCacheWhenSignedInAttributeTest
    {
        private static HttpCachePolicyBase Run(bool signedIn)
        {
            var filter = typeof(ReportController).GetMethod("Index").GetCustomAttributes(typeof(NoCacheAttribute), true).Cast<NoCacheAttribute>().SingleOrDefault();
            Assert.IsNotNull(filter, "The report has no rule for storing pages");

            var context = MemberAccessTest.Request(signedIn);
            var cache = A.Fake<HttpCachePolicyBase>();
            A.CallTo(() => context.Response.Cache).Returns(cache);
            var controller = new ControllerContext(context, new RouteData(), A.Fake<ControllerBase>());
            filter.OnActionExecuted(new ActionExecutedContext(controller, A.Fake<ActionDescriptor>(), false, null));
            return cache;
        }

        [TestMethod]
        public void Report_is_not_stored_when_signed_in()
        {
            var cache = Run(signedIn: true);

            A.CallTo(() => cache.SetNoStore()).MustHaveHappened();
            A.CallTo(() => cache.SetCacheability(HttpCacheability.NoCache)).MustHaveHappened();
        }

        [TestMethod]
        public void Report_headers_are_unchanged_when_signed_out()
        {
            var cache = Run(signedIn: false);

            A.CallTo(cache).MustNotHaveHappened();
        }
    }
}
