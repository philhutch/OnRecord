using OnRecord.SiteBuilder;

// A thin host: it reads the command line and runs StaticSiteBuilder. All the content comes from RecordQueries.
return await SiteBuilderCommand.RunAsync(args, Console.Out, Console.Error);
