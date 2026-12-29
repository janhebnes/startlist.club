using System.Web.Mvc;

/// <summary>
/// For pages that show more to members: a page made for someone signed in is never stored, so the back button fetches it
/// again after signing out. Pages for signed-out visitors keep their headers.
/// </summary>
public class NoCacheWhenSignedInAttribute : NoCacheAttribute
{
    public override void OnActionExecuted(ActionExecutedContext filterContext)
    {
        if (filterContext.HttpContext.User?.Identity?.IsAuthenticated == true)
            base.OnActionExecuted(filterContext);
    }
}
