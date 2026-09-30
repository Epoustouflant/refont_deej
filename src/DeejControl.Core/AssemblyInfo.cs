using System.Runtime.CompilerServices;

// Lets the test project construct ConfigService with a temp-directory override
// (the internal constructor in ConfigService.cs) without exposing that seam publicly.
[assembly: InternalsVisibleTo("DeejControl.Core.Tests")]
