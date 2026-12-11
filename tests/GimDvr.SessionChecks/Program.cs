using GimDvr;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Security.Claims;

var clock=new TestClock();var revoked=false;var checks=0;
void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
var builder=WebApplication.CreateBuilder();builder.Logging.ClearProviders();builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Services.AddAuthentication("Cookies").AddCookie("Cookies",o=>{
 o.TimeProvider=clock;o.ExpireTimeSpan=TimeSpan.FromDays(14);o.SlidingExpiration=true;
 o.Events.OnValidatePrincipal=ctx=>{if(revoked)ctx.RejectPrincipal();return Task.CompletedTask;};
 o.Events.OnRedirectToLogin=ctx=>{ctx.Response.StatusCode=401;return Task.CompletedTask;};
});builder.Services.AddAuthorization();
await using var app=builder.Build();app.UseAuthentication();app.UseAuthorization();
app.MapPost("/login",async(HttpContext ctx)=>{var user=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(ClaimTypes.NameIdentifier,"fixture"),new Claim("stamp","fixture-stamp")},"Cookies"));await ctx.SignInAsync(RememberedSession.Principal(user),RememberedSession.Properties());return Results.NoContent();});
app.MapGet("/me",()=>Results.Ok()).RequireAuthorization();app.MapPost("/logout",async(HttpContext ctx)=>{await ctx.SignOutAsync();return Results.NoContent();}).RequireAuthorization();
await app.StartAsync();using var client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){BaseAddress=new Uri(app.Urls.Single())};
using var login=await client.PostAsync("/login",null);var setCookie=login.Headers.GetValues("Set-Cookie").Single();var cookie=setCookie.Split(';')[0];
Check(login.StatusCode==HttpStatusCode.NoContent&&setCookie.Contains("9999"),"actual cookie handler issues remembered ticket with year9999 expiration");
Check(RememberedSession.Properties().AllowRefresh==false,"remembered ticket cannot overflow during sliding renewal");
var userCheck=RememberedSession.Principal(new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("stamp","keep")},"Cookies")));
Check(RememberedSession.IsRemembered(userCheck)&&userCheck.HasClaim("stamp","keep"),"remember marker preserves revocation stamp");
client.DefaultRequestHeaders.Add("Cookie",cookie);
foreach(var days in new[]{1,30,365,365*30}){clock.Advance(TimeSpan.FromDays(days));using var response=await client.GetAsync("/me");Check(response.StatusCode==HttpStatusCode.OK&&!response.Headers.Contains("Set-Cookie"),"ticket remains valid without sliding arithmetic after "+days+" more days");}
revoked=true;using(var response=await client.GetAsync("/me"))Check(response.StatusCode==HttpStatusCode.Unauthorized,"revoked principal is rejected even with nonexpiring remembered ticket");
revoked=false;using(var response=await client.PostAsync("/logout",null))Check(response.Headers.GetValues("Set-Cookie").Any(x=>x.Contains("expires=Thu, 01 Jan 1970")),"explicit signout deletes persistent client cookie");
client.DefaultRequestHeaders.Remove("Cookie");using(var response=await client.GetAsync("/me"))Check(response.StatusCode==HttpStatusCode.Unauthorized,"signed-out client cannot access authenticated endpoint");
await app.StopAsync();Console.WriteLine($"{checks} actual cookie middleware checks passed; local fixture only.");
sealed class TestClock:TimeProvider{DateTimeOffset now=new(2026,11,14,0,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>now;public void Advance(TimeSpan amount)=>now+=amount;}
