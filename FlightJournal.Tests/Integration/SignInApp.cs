using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FlightJournal.Web;
using FlightJournal.Web.Models;
using Microsoft.AspNet.Identity;
using Microsoft.AspNet.Identity.Owin;
using Microsoft.Owin;
using Microsoft.Owin.Builder;
using Microsoft.Owin.Security;
using Microsoft.Owin.Security.DataProtection;
using Owin;
using SignInStatus = FlightJournal.Web.Models.SignInStatus;
using AppFunc =System.Func<System.Collections.Generic.IDictionary<string, object>, System.Threading.Tasks.Task>;

namespace FlightJournal.Tests.Integration
{
    /// <summary>
    /// One browser using the app's own sign-in setup (Startup.ConfigureAuth) in memory: real user manager, real cookies that
    /// are kept between requests. Messages are collected instead of sent.
    /// </summary>
    internal sealed class SignInApp
    {
        private readonly AppFunc _app;
        private readonly Dictionary<string, string> _cookies = new Dictionary<string, string>();
        private Func<IOwinContext, Task> _request;

        public readonly List<IdentityMessage> Mail = new List<IdentityMessage>();
        public readonly List<IdentityMessage> Sms = new List<IdentityMessage>();

        public SignInApp()
        {
            var builder = new AppBuilder();
            builder.Properties["host.AppName"] = "Test";
            builder.SetDataProtectionProvider(new NoProtection());
            new Startup().ConfigureAuth(builder);
            builder.Run(context => _request(context));
            _app = (AppFunc)builder.Build(typeof(AppFunc));
        }

        /// <summary>One request. Cookies set by it are sent with the next one.</summary>
        public T Request<T>(Func<IOwinContext, ApplicationUserManager, SignInHelper, Task<T>> action)
        {
            return Task.Run(() => RequestAsync(action)).GetAwaiter().GetResult();
        }

        private async Task<T> RequestAsync<T>(Func<IOwinContext, ApplicationUserManager, SignInHelper, Task<T>> action)
        {
            var result = default(T);
            _request = async context =>
            {
                var manager = context.GetUserManager<ApplicationUserManager>();
                manager.EmailService = new Recorder(Mail);
                manager.SmsService = new Recorder(Sms);
                result = await action(context, manager, new SignInHelper(manager, context.Authentication));
            };

            var owin = new OwinContext();
            owin.Request.Method = "GET";
            owin.Request.Scheme = "http";
            owin.Request.Host = new HostString("localhost");
            owin.Request.PathBase = new PathString("");
            owin.Request.Path = new PathString("/");
            if (_cookies.Any())
                owin.Request.Headers["Cookie"] = string.Join("; ", _cookies.Select(c => c.Key + "=" + c.Value));
            var beforeHeaders = new Stack<Action>();
            owin.Environment["server.OnSendingHeaders"] = new Action<Action<object>, object>((callback, state) => beforeHeaders.Push(() => callback(state)));

            await _app(owin.Environment);
            while (beforeHeaders.Any())
                beforeHeaders.Pop()();
            foreach (var header in owin.Response.Headers.GetValues("Set-Cookie") ?? new List<string>())
                Keep(header);
            return result;
        }

        private void Keep(string setCookie)
        {
            var pair = setCookie.Split(';')[0];
            var name = pair.Substring(0, pair.IndexOf('='));
            var value = pair.Substring(name.Length + 1);
            if (value == "" || setCookie.IndexOf("1970", StringComparison.Ordinal) > pair.Length)
                _cookies.Remove(name);
            else
                _cookies[name] = value;
        }

        /// <summary>The signed-in visitor as the pages see it, or null when nobody is signed in.</summary>
        public ClaimsPrincipal Visitor()
        {
            return Request((context, manager, helper) =>
            {
                var user = context.Authentication.User;
                return Task.FromResult(user?.Identity != null && user.Identity.IsAuthenticated ? user : null);
            });
        }

        public SignInStatus TypeNumber(string number)
        {
            return Request((context, manager, helper) => helper.MobilSignIn(number, false));
        }

        public SignInStatus TypePassword(string email, string password)
        {
            return Request((context, manager, helper) => helper.PasswordSignIn(email, password, false, false));
        }

        public bool AskForCode(string provider)
        {
            return Request((context, manager, helper) => helper.SendTwoFactorCode(provider));
        }

        public SignInStatus TypeCode(string provider, string code)
        {
            return Request((context, manager, helper) => helper.TwoFactorSignIn(provider, code, false, false));
        }

        public static string CodeIn(IdentityMessage message)
        {
            return Regex.Match(message.Body, @"\d{6}").Value;
        }

        private sealed class Recorder : IIdentityMessageService
        {
            private readonly List<IdentityMessage> _messages;

            public Recorder(List<IdentityMessage> messages)
            {
                _messages = messages;
            }

            public Task SendAsync(IdentityMessage message)
            {
                _messages.Add(message);
                return Task.FromResult(0);
            }
        }

        private sealed class NoProtection : IDataProtectionProvider, IDataProtector
        {
            public IDataProtector Create(params string[] purposes) => this;
            public byte[] Protect(byte[] userData) => userData;
            public byte[] Unprotect(byte[] protectedData) => protectedData;
        }
    }
}
