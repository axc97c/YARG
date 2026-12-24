using System;
using NUnit.Framework;
using RockHero.Sync;
using YARG.Online;

namespace YARG.Tests.EditMode.Online
{
    public class DownloadMeterTests
    {
        private double _time;
        private DownloadMeter _meter;

        [SetUp]
        public void SetUp()
        {
            _time = 100;
            _meter = new DownloadMeter(() => _time);
        }

        private void Report(double time, long done, long total, bool waiting = false)
        {
            _time = time;
            _meter.Report(new SyncProgress
            {
                Stage = SyncStage.Downloading, BytesDone = done, BytesTotal = total, WaitingForServer = waiting,
            });
        }

        [Test]
        public void ContentAndGameShareOneBar()
        {
            _meter.Begin(300, 100);
            Report(100, 150, 300);
            Assert.AreEqual(0.375f, _meter.GetStatus().Share);

            _meter.NextPart();
            Assert.AreEqual(300, _meter.GetStatus().Total - 100);
            Report(110, 50, 100);
            Assert.AreEqual(350, _meter.GetStatus().Done);
            Assert.AreEqual(400, _meter.GetStatus().Total);
        }

        [Test]
        public void SpeedComesFromTheLastTenSeconds()
        {
            _meter.Begin(10_000, 0);
            Report(100, 0, 10_000);
            Report(101, 5000, 10_000);
            Assert.AreEqual(0, _meter.GetStatus().Speed, "Too early to tell");

            for (int second = 2; second <= 20; second++)
            {
                Report(100 + second, 5000 + second * 100, 10_000);
            }

            var status = _meter.GetStatus();
            Assert.AreEqual(100, status.Speed, 0.01);
            Assert.AreEqual(TimeSpan.FromSeconds(30), status.TimeLeft);
        }

        [Test]
        public void NoSpeedWhileWaitingForTheServer()
        {
            _meter.Begin(1000, 0);
            Report(100, 0, 1000);
            Report(105, 500, 1000);
            Report(110, 500, 1000, waiting: true);

            Assert.IsTrue(_meter.GetStatus().Report.WaitingForServer);
            Assert.IsNull(_meter.GetStatus().TimeLeft);
            Assert.AreEqual(0.5f, _meter.GetStatus().Share);
        }

        [Test]
        public void OtherStagesCountFiles()
        {
            _meter.Report(new SyncProgress { Stage = SyncStage.Checking, FilesDone = 3, FilesTotal = 12, BytesDone = 1, BytesTotal = 2 });

            Assert.AreEqual(0.25f, _meter.GetStatus().Share);
        }
    }
}
