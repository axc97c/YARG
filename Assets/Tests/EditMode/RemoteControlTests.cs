using System;
using System.Linq;
using NUnit.Framework;

namespace YARG.Tests.EditMode
{
    /// <summary>
    /// Covers the timing of remotely played inputs, and who may send them. The code lives in Assembly-CSharp, which
    /// test assemblies cannot reference, so it is reached by reflection.
    /// </summary>
    public class RemoteControlTests
    {
        private static readonly Type Queue = Production("YARG.Remote.RemoteInputQueue");
        private static readonly Type Input = Production("YARG.Remote.RemoteInputEvent");

        private object _queue;

        [SetUp]
        public void SetUp()
        {
            _queue = Activator.CreateInstance(Queue);
        }

        [Test]
        public void EventsComeInTimeOrderAndKeepTheirOrderWithinAMoment()
        {
            Add(2, "strum");
            Add(1, "green");
            Add(2, "release");
            Add(1, "red");

            var taken = Enumerable.Range(0, 4).Select(_ => TakeDue(10, 10, 0).Control).ToArray();
            Assert.AreEqual(new[] { "green", "red", "strum", "release" }, taken);
        }

        [Test]
        public void EventsWaitForTheirTime()
        {
            Add(5, "green");

            Assert.IsNull(TakeDue(100, 4.99, 4.9).Control);
            Assert.AreEqual(1, Count("Queued"));

            Assert.AreEqual("green", TakeDue(100, 5, 4.9).Control);
            Assert.AreEqual(0, Count("Queued"));
            Assert.AreEqual(1, Count("Sent"));
            Assert.AreEqual(0, Count("Late"));
            Assert.IsNull(TakeDue(100, 6, 5).Control);
        }

        [TestCase(1, 99.98)]
        [TestCase(2, 99.99)]
        [TestCase(0.5, 99.96)]
        public void TimestampIsWhenTheEventWasDue(double songSpeed, double expected)
        {
            Add(5, "green");
            Assert.AreEqual(expected, TakeDue(100, 5.02, 4.9, songSpeed).Timestamp, 1e-9);
        }

        [Test]
        public void LateEventsMoveUpToTheLastUpdate()
        {
            Add(3, "green");
            Add(4.95, "red");

            Assert.AreEqual(99.9, TakeDue(100, 5, 4.9).Timestamp, 1e-9);
            Assert.AreEqual(1, Count("Late"));

            Assert.AreEqual(99.95, TakeDue(100, 5, 4.9).Timestamp, 1e-9);
            Assert.AreEqual(1, Count("Late"));
            Assert.AreEqual(2, Count("Sent"));
        }

        [Test]
        public void ClearingForgetsEventsAndCounts()
        {
            Add(1, "green");
            Add(9, "red");
            TakeDue(100, 5, 4.9);

            Queue.GetMethod("Clear").Invoke(_queue, null);

            Assert.AreEqual(0, Count("Queued"));
            Assert.AreEqual(0, Count("Sent"));
            Assert.AreEqual(0, Count("Late"));
        }

        [TestCase("127.0.0.1:5000", null, true)]
        [TestCase("localhost:5000", null, false)]
        [TestCase("127.0.0.1:5001", null, false)]
        [TestCase("evil.example:5000", null, false)]
        [TestCase(null, null, false)]
        [TestCase("127.0.0.1:5000", "https://evil.example", false)]
        [TestCase("127.0.0.1:5000", "null", false)]
        public void OnlyLocalCommandsAreAllowed(string host, string origin, bool expected)
        {
            var isAllowed = Production("YARG.Remote.RemoteRequestGuard").GetMethod("IsAllowed");
            Assert.AreEqual(expected, isAllowed.Invoke(null, new object[] { host, origin, 5000 }));
        }

        private void Add(double time, string control)
        {
            Queue.GetMethod("Add").Invoke(_queue, new[] { Activator.CreateInstance(Input, time, control, 1f) });
        }

        /// <returns>The control of the event that was due, or null if there was none.</returns>
        private (string Control, double Timestamp) TakeDue(double now, double chartNow, double lastUpdate,
            double songSpeed = 1)
        {
            var arguments = new object[] { now, chartNow, lastUpdate, songSpeed, null, null };
            Queue.GetMethod("TryTakeDue").Invoke(_queue, arguments);
            return ((string) Input.GetField("Control").GetValue(arguments[4]), (double) arguments[5]);
        }

        private int Count(string property) => (int) Queue.GetProperty(property).GetValue(_queue);

        private static Type Production(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).First(type => type != null);
    }
}
