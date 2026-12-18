using System;
using System.Threading;
using BroforceAndroid;

// Standalone test for Port/runtime/LanDiscovery.cs (no Unity, no game assembly):
// starts a host responder and the subnet scanner in one process and expects the room
// to show up. Run via Tools/mp-server/lan_test.sh.
internal static class LanDiscoveryTest
{
    static int Main()
    {
        // Host and scanner share one process here, so allow listing our own room;
        // the game itself keeps this off (hosts must not see their own room).
        LanDiscovery.IncludeLocalRooms = true;
        // Rich metadata (players capacity level retWM hard hardcore campaign gameMode hostName password)
        LanDiscovery.SetHostMeta("2 3 7 0 1 0 vietnam Campaign Host_1 pass%20word");
        LanDiscovery.StartHost("TestRoom", 1050, 47777);

        LanRoom[] rooms = new LanRoom[0];
        for (int i = 0; i < 80; i++)
        {
            rooms = LanDiscovery.Discover(47777);
            if (rooms.Length > 0) break;
            Thread.Sleep(100);
        }

        Console.WriteLine("[lan] status: " + LanDiscovery.Status());
        Console.WriteLine("[lan] rooms=" + rooms.Length);
        for (int i = 0; i < rooms.Length; i++)
            Console.WriteLine("[lan]   " + rooms[i].Name + " " + rooms[i].IP + ":" + rooms[i].Port
                + " players=" + rooms[i].Players + "/" + rooms[i].Capacity
                + " mode=" + rooms[i].GameMode + " campaign=" + rooms[i].CampaignName
                + " host=" + rooms[i].HostName + " level=" + rooms[i].LevelNumber);

        System.Net.IPAddress parsedIp = null;
        bool ok = rooms.Length > 0
            && rooms[0].Name == "TestRoom"
            && rooms[0].Port == 1050
            && System.Net.IPAddress.TryParse(rooms[0].IP, out parsedIp)
            && LanDiscovery.IsUsableIp(parsedIp)
            && rooms[0].Players == 2 && rooms[0].Capacity == 3 && rooms[0].LevelNumber == 7
            && rooms[0].HardMode && !rooms[0].ReturnToWorldMap
            && rooms[0].CampaignName == "vietnam" && rooms[0].GameMode == "Campaign"
            && rooms[0].HostName == "Host_1" && rooms[0].Password == "pass word";

        LanDiscovery.Stop();
        Console.WriteLine(ok ? "RESULT: PASS" : "RESULT: FAIL");
        return ok ? 0 : 1;
    }
}
