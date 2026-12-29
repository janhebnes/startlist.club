using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Web;
using System.Web.Mvc;
using System.Web.Routing;
using FakeItEasy;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.Owin;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// Calls a page of the app inside a <see cref="SignInApp"/> request, with the posted form bound and validated as MVC does it.
    /// Filters, such as the sign-in check and the anti-forgery check, are not run.
    /// </summary>
    internal static class PageCall
    {
        public static ActionResult Post<TController>(this SignInApp app, string action, NameValueCollection form) where TController : Controller
        {
            return app.Request((context, manager, helper) => Call<TController>(context, manager, action, true, form));
        }

        public static ActionResult Get<TController>(this SignInApp app, string action, NameValueCollection query = null) where TController : Controller
        {
            return app.Request((context, manager, helper) => Call<TController>(context, manager, action, false, query ?? new NameValueCollection()));
        }

        private static async Task<ActionResult> Call<TController>(IOwinContext context, ApplicationUserManager manager, string action, bool post, NameValueCollection values) where TController : Controller
        {
            var controller = typeof(TController).GetConstructor(new[] { typeof(ApplicationUserManager), typeof(ApplicationRoleManager) }) != null
                ? (Controller)Activator.CreateInstance(typeof(TController), manager, context.Get<ApplicationRoleManager>())
                : (Controller)Activator.CreateInstance(typeof(TController), manager);

            var http = A.Fake<HttpContextBase>();
            A.CallTo(() => http.Items).Returns(new Hashtable { ["owin.Environment"] = context.Environment });
            A.CallTo(() => http.User).Returns(context.Authentication.User);
            A.CallTo(() => http.Request.Url).Returns(new Uri("http://localhost/"));
            controller.ControllerContext = new ControllerContext(http, new RouteData(), controller);
            controller.Url = new UrlHelper(controller.ControllerContext.RequestContext, new RouteCollection());
            controller.ValueProvider = new NameValueCollectionValueProvider(values, CultureInfo.InvariantCulture);

            var method = typeof(TController).GetMethods().Single(m => m.Name == action && m.IsDefined(typeof(HttpPostAttribute), false) == post);
            var descriptor = new ReflectedActionDescriptor(method, action, new ReflectedControllerDescriptor(typeof(TController)));
            var bound = new Binder().Bind(controller.ControllerContext, descriptor);
            var result = method.Invoke(controller, descriptor.GetParameters().Select(p => bound[p.ParameterName]).ToArray());
            return result is Task<ActionResult> task ? await task : (ActionResult)result;
        }

        private sealed class Binder : ControllerActionInvoker
        {
            public IDictionary<string, object> Bind(ControllerContext context, ActionDescriptor action) => GetParameterValues(context, action);
        }

        /// <summary>Asks a question about the signed-in visitor on a page under /{club}, as the views do.</summary>
        public static bool OnClubPage(this SignInApp app, string club, Func<IPrincipal, bool> question)
        {
            return app.Request((context, manager, helper) =>
            {
                var current = new HttpContext(new HttpRequest("", "http://localhost/" + club, ""), new HttpResponse(TextWriter.Null));
                current.Items["owin.Environment"] = context.Environment;
                current.User = context.Authentication.User;
                var existingFiles = RouteTable.Routes.RouteExistingFiles;
                RouteTable.Routes.RouteExistingFiles = true; // no web folder here
                RouteTable.Routes.Add(new ClubPage(club));
                HttpContext.Current = current;
                try
                {
                    return Task.FromResult(question(current.User));
                }
                finally
                {
                    HttpContext.Current = null;
                    RouteTable.Routes.Clear();
                    RouteTable.Routes.RouteExistingFiles = existingFiles;
                }
            });
        }

        private sealed class ClubPage : RouteBase
        {
            private readonly string _club;

            public ClubPage(string club)
            {
                _club = club;
            }

            public override RouteData GetRouteData(HttpContextBase httpContext)
            {
                var data = new RouteData();
                data.Values["club"] = _club;
                return data;
            }

            public override VirtualPathData GetVirtualPath(RequestContext requestContext, RouteValueDictionary values) => null;
        }
    }
}
