namespace YARG.Remote
{
    /// <summary>
    /// Decides which HTTP requests the remote control server accepts. Web pages open in a browser on this PC can also
    /// reach localhost, so anything that looks like it came from one is refused.
    /// </summary>
    public static class RemoteRequestGuard
    {
        /// <param name="host">The Host header, which gives away a page using DNS rebinding.</param>
        /// <param name="origin">The Origin header, which browsers add to requests that change something.</param>
        public static bool IsAllowed(string host, string origin, int port)
        {
            return host == $"127.0.0.1:{port}" && origin == null;
        }
    }
}
