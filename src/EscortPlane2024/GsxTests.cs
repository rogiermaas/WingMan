using System.Text.Json;

namespace EscortPlane2024;

internal static class GsxTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(GsxMonitor.Port([])==8744,"Couatl default port");
        check(GsxMonitor.Port(["[other]","remote_server_port=8200","[GSX]"," remote_server_port = 9021 ; custom"])==9021,
            "Couatl custom port in GSX section");
        foreach(var value in new[]{"0","-1","65536","test","host:9001"})
            check(GsxMonitor.Port(["[gsx]","remote_server_port="+value])==8744,"Reject invalid Couatl port "+value);
        static JsonElement Json(string value) => JsonSerializer.Deserialize<JsonElement>(value);
        const string hello="""{"type":"hello","engine":"couatl","protocol":1,"sim":"MSFS","gsxRunning":true,"capabilities":["state","services"]}""";
        check(GsxMonitor.Compatible(Json(hello)),"Couatl Remote API v2 uses wire protocol 1");
        check(!GsxMonitor.Compatible(Json(hello.Replace("couatl","other"))) &&
            !GsxMonitor.Compatible(Json(hello.Replace("state","settings"))) &&
            !GsxMonitor.Compatible(Json(hello.Replace(":1,",":2,"))),"Check the provider and capability before subscribing");
        var state=GsxMonitor.Parse(Json("""{"type":"snapshot","airport":{"icao":"EHAM"},"parking":"Gate A12","services":[{"id":"Boarding","state":"performing"}]}"""),new("",0));
        check(state.Services==GroundFlags.Boarding && state.Stand=="Gate A12","GSX snapshot includes active services");
        var patch=GsxMonitor.Parse(Json("""{"type":"patch","path":"/services","value":[{"id":"Boarding","state":"performing","waiting":true}]}"""),state);
        check(patch.Services==0 && patch.Stand==state.Stand,"Waiting services remain quiet");
        check(GsxMonitor.Parse(Json("""{"type":"event","gsxRunning":false}"""),state)==new GsxMonitor.Status("",0),"Clear service data on engine restart");

        check(GsxMonitor.Parse(Json("""{"type":"patch","path":"/airport","value":{"icao":"EHAM"}}"""),state)==state &&
            GsxMonitor.Parse(Json("""{"type":"patch","path":"/airport","value":{"icao":"OMDB"}}"""),state)==new GsxMonitor.Status("OMDB",0),
            "Only a change of airport clears the previous stand and services");
        var temp = Directory.CreateTempSubdirectory("WingMan-GSX-");
        try
        {
            File.WriteAllText(Path.Combine(temp.FullName,"manifest.json"),"{}");
            check(!GsxInstallation.HasModels(temp.FullName),"A package manifest alone does not provide models");
            temp.CreateSubdirectory(@"SimObjects\GroundVehicles\FSDT_BaggageWagon_Closed");
            check(GsxInstallation.HasModels(temp.FullName),"Find GSX ground vehicle package");
        }
        finally { temp.Delete(true); }
    }
}
