using System;
using System.Collections.Generic;
using System.Threading;

namespace Alpaxis.Forge.Remote.Tools;

/// <summary>The answers of a server that a tool of an agent waits for; the windows leave these alone.</summary>
internal sealed class ClaimedAnswers
{
	private const string Any = "*";
	private readonly Lock _gate = new();
	private readonly List<Entry> _claims = [];

	/// <summary>Claims the next answer of a kind until the result is disposed.</summary>
	/// <param name="kind">The kind, such as "rights".</param>
	/// <param name="key">The account it is about, or "*" for any.</param>
	public IDisposable Claim(string kind, string key)
	{
		var entry = new Entry(this, kind, key);
		lock (_gate)
			_claims.Add(entry);
		return entry;
	}

	/// <summary>Tells whether an answer is claimed; the claim is used up by this.</summary>
	/// <param name="kind">The kind.</param>
	/// <param name="key">The account it is about.</param>
	public bool TryTake(string kind, string key)
	{
		lock (_gate)
			return (_claims.Find(claim => claim.Kind == kind && claim.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? _claims.Find(claim => claim.Kind == kind && claim.Key == Any)) is { } found && _claims.Remove(found);
	}

	private sealed class Entry(ClaimedAnswers claims, string kind, string key) : IDisposable
	{
		public string Kind => kind;
		public string Key => key;

		public void Dispose()
		{
			lock (claims._gate)
				claims._claims.Remove(this);
		}
	}
}
