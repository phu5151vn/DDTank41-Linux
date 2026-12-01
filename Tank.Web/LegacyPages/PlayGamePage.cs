using System;
using System.Configuration;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.SessionState;
using Tank.Flash;

namespace Tank.Web.LegacyPages
{
    /// <summary>
    /// Port of Tank.Flash/playgame.aspx. Renders the original playgame.aspx markup (filling the
    /// &lt;%= %&gt; expressions) so the page looks the same, and since browsers no longer ship a
    /// Flash plugin it can also inject the Ruffle emulator and shows the direct Loading.swf URL
    /// to open in a standalone Flash Player projector.
    /// </summary>
    public class PlayGamePage : IHttpHandler, IRequiresSessionState
    {
        /// <summary>
        /// Volume slider for the whole game. The client changes music volume / mutes music through
        /// NetStream.soundTransform, which Ruffle does not implement, so its own music setting has no
        /// effect; Ruffle's player volume does work (it applies to music and sound effects alike).
        /// </summary>
        private const string RuffleVolumeControl =
            "<label style=\"margin-right:14px;white-space:nowrap\">Sound <input id=\"ddtVolume\" type=\"range\" min=\"0\" max=\"100\" style=\"vertical-align:middle\"> <span id=\"ddtVolumeText\"></span></label>"
            + "<script>(function () {"
            + "var input = document.getElementById('ddtVolume'), text = document.getElementById('ddtVolumeText'), value = 100;"
            + "try { var saved = localStorage.getItem('ddtVolume'); if (saved !== null) value = +saved; } catch (e) {}"
            + "function apply() { text.textContent = value + '%'; document.querySelectorAll('ruffle-object, ruffle-embed, ruffle-player').forEach(function (p) { try { p.volume = value / 100; } catch (e) {} }); }"
            + "input.value = value; input.addEventListener('input', function () { value = +input.value; try { localStorage.setItem('ddtVolume', value); } catch (e) {} apply(); });"
            + "apply(); setInterval(apply, 2000);"
            + "})();</script>";

        /// <summary>
        /// Phone / tablet layout. The page was built for a 1000x600 plugin on a desktop: on a phone it had no
        /// viewport, so Safari laid it out at 980px and the game overflowed. On touch or small screens the
        /// player is scaled to fit the screen at 5:3 (Ruffle scales the stage with it), page zoom, scrolling and
        /// the long-press menu are disabled, the bottom bar is folded behind a button, and a portrait screen
        /// is asked to turn sideways. Desktop browsers keep the original layout.
        /// </summary>
        private const string MobileHead =
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no\">"
            + "<style>"
            + "#ddtBarToggle, #ddtRotate { display:none; }"
            + "@media (pointer: coarse), (max-width: 1000px), (max-height: 640px) {"
            + "html, body { width:100%; height:100%; overflow:hidden; overscroll-behavior:none; background-color:#000; touch-action:manipulation; -webkit-text-size-adjust:100%; }"
            + "object, embed, ruffle-object, ruffle-embed {"
            + " width:min(100vw, calc(100vh * 5 / 3)) !important; height:min(100vh, calc(100vw * 3 / 5)) !important;"
            + " width:min(100vw, calc(100dvh * 5 / 3)) !important; height:min(100dvh, calc(100vw * 3 / 5)) !important;"
            + " display:block; touch-action:none; -webkit-user-select:none; user-select:none; -webkit-touch-callout:none; }"
            + "#ddtBar { display:none; bottom:auto !important; top:0; font-size:11px !important; }"
            + "#ddtBar.open { display:block; }"
            + "#ddtBarToggle { display:block; position:fixed; left:4px; bottom:4px; z-index:10; width:30px; height:30px; padding:0; border:0; border-radius:15px; background:#000a; color:#ddd; font:16px sans-serif; opacity:.6; }"
            + "}"
            + "@media (pointer: coarse) and (orientation: portrait) {"
            + "#ddtRotate { display:flex; position:fixed; inset:0; z-index:20; align-items:center; justify-content:center; text-align:center; padding:24px; background:#000d; color:#fff; font:18px sans-serif; }"
            + "#ddtRotate.hidden { display:none; }"
            + "}"
            + "</style>";

        /// <summary>Button that shows / hides the bottom bar, and the "turn your phone" notice (tap to dismiss).</summary>
        private const string MobileBody =
            "<button id=\"ddtBarToggle\" type=\"button\" aria-label=\"Settings\" onclick=\"document.getElementById('ddtBar').classList.toggle('open')\">&#9881;</button>"
            + "<div id=\"ddtRotate\" onclick=\"this.classList.add('hidden')\">H&atilde;y xoay ngang &#273;i&#7879;n tho&#7841;i &#273;&#7875; ch&#417;i.<br><br>(Ch&#7841;m &#273;&#7875; &#273;&oacute;ng)</div>";

        public bool IsReusable => false;

        private static string Setting(string key) => ConfigurationManager.AppSettings[key];

        public void ProcessRequest(HttpContext context)
        {
            string loginOnUrl = Setting("LoginOnUrl");
            string username = context.Session["username"] as string;
            string sessionPassword = context.Session["password"] as string;
            string user = HttpUtility.UrlDecode(context.Request["user"]);
            string key = HttpUtility.UrlDecode(context.Request["key"]);
            // The original page tested `== null && ...ToString()`, which threw on an empty session.
            if (string.IsNullOrEmpty(username) || sessionPassword == null || !LoadingManager.Login(user, sessionPassword))
            {
                if (!string.IsNullOrEmpty(username))
                {
                    LoadingManager.Remove(username);
                }
                context.Response.Redirect(loginOnUrl, false);
                return;
            }
            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(key))
            {
                context.Response.Redirect(loginOnUrl, false);
                return;
            }

            string editby = context.Request["editby"] == null ? "" : HttpUtility.UrlDecode(context.Request["editby"]);
            string content = "user=" + HttpUtility.UrlEncode(user) + "&key=" + HttpUtility.UrlEncode(key);
            string autoParam = "editby=" + HttpUtility.UrlEncode(editby);
            string flash = Setting("FlashSite");
            string config = Setting("FlashConfig");
            string swfUrl = flash + "Loading.swf?" + content + "&config=" + config;

            string template = File.ReadAllText(Path.Combine(WebSettings.Current.SiteRoot, "playgame.aspx"));
            template = Regex.Replace(template, @"<%@[^%]*%>\s*", "");
            string html = template
                .Replace("<%=Flash %>", WebUtility.HtmlEncode(flash))
                .Replace("<%=Content %>", WebUtility.HtmlEncode(content))
                .Replace("<%=Config %>", WebUtility.HtmlEncode(config))
                .Replace("<%=AutoParam %>", WebUtility.HtmlEncode(autoParam))
                .Replace(" runat=\"server\"", "");

            string extra =
                MobileBody
                + "<div id=\"ddtBar\" style=\"position:fixed;left:0;right:0;bottom:0;padding:6px 10px;background:#000c;color:#ddd;font:12px sans-serif;word-break:break-all\">"
                + (WebSettings.Current.Ruffle ? RuffleVolumeControl : "")
                + "Standalone Flash Player: <code style=\"user-select:all\">" + WebUtility.HtmlEncode(swfUrl) + "</code>"
                + (WebSettings.Current.Ruffle ? " &middot; running in Ruffle (Flash emulator)" : "")
                + "</div>";
            if (WebSettings.Current.Ruffle)
            {
                // deviceFontRenderer "canvas": text in device fonts (most of the UI) is drawn with the browser's
                // fonts; Ruffle's built-in fallback font has no Vietnamese stacked diacritics (ắ, ầ, ậ...).
                extra = "<script>window.RufflePlayer = window.RufflePlayer || {}; window.RufflePlayer.config = { allowScriptAccess: true, autoplay: \"on\", unmuteOverlay: \"hidden\", logLevel: \"info\", deviceFontRenderer: \"canvas\", socketProxy: " + SocketProxy.RuffleConfig(WebSettings.Current) + " };</script>"
                    + "<script src=\"" + WebUtility.HtmlEncode(WebSettings.Current.RuffleUrl) + "\"></script>" + extra;
            }
            html = html.Replace("</head>", MobileHead + "</head>");
            html = html.Replace("</body>", extra + "</body>");

            context.Response.ContentType = "text/html";
            context.Response.Write(html);
        }
    }
}
