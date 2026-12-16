using LogseqSync.Core;
using LogseqSync.Core.Clients;
using LogseqSync.Cli;

Console.OutputEncoding = System.Text.Encoding.UTF8;
var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
LogseqSyncService CreateService()
{
    var config = new ConfigStore().Load();
    config.Validate();
    return new LogseqSyncService(new TududiClient(http, config), new LogseqClient(http, config), new FileSyncLock());
}
return await CommandLine.RunAsync(args, Console.Out, Console.Error, CreateService, DateOnly.FromDateTime(DateTime.Today));
