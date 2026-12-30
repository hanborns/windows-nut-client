using FakeUps;

// Usage: FakeUps PORT FILE. FILE holds "name: value" lines (like NUT's dummy-ups) and is read every second.
var server = new FakeNutServer(int.Parse(args[0])) { Password = "secret" };
Console.WriteLine($"UPS '{server.UpsName}' on 127.0.0.1:{server.Port}, user {server.User}, password {server.Password}");
while (true)
{
    if (File.Exists(args[1]))
    {
        foreach (var line in File.ReadAllLines(args[1]))
            if (line.Split(':', 2) is [var name, var value]) server.Variables[name.Trim()] = value.Trim();
    }
    Thread.Sleep(1000);
}
