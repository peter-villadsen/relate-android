var dir = Path.GetFullPath(args[0]); Directory.CreateDirectory(dir);
ClSpike.SpikeTests.Run(dir, args.Length > 1 ? args[1] : "win", Console.WriteLine);
return ClSpike.SpikeTests.Failures;
