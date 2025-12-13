using System;

namespace Simple.Testing.ClientFramework;

public class ExpectedExceptionDidNotOccurException : Exception
{
	public ExpectedExceptionDidNotOccurException(Exception innerException)
		: base((innerException == null) ? "Expected Exception did not occur " : string.Concat("Caught ", innerException.GetType(), " instead"), innerException)
	{
	}
}
