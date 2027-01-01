using ONI_Together.Networking;
using ONI_Together.Networking.OxySync.Packets;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class SaveTransferGateTests
    {
        [UnitTest(name: "Save transfer gate blocks gameplay packets only for the transferring client", category: "Networking")]
        public static UnitTestResult TransferGateBlocksOnlyTransferringClient()
        {
            const ulong transferring = ulong.MaxValue - 101;
            const ulong other = ulong.MaxValue - 102;

            SaveFileTransferManager.CancelTransfersForClient(transferring);
            try
            {
                SaveFileTransferManager.BeginTransfer(transferring);
                if (!SaveFileTransferManager.HasActiveTransfers)
                    return UnitTestResult.Fail("BeginTransfer did not activate the transfer gate");
                if (!SaveFileTransferManager.IsTransferActive(transferring))
                    return UnitTestResult.Fail("Transferring client was not tracked");

                var gameplay = new SyncVarPacket();
                if (!SaveFileTransferManager.BlocksOutbound(transferring, gameplay))
                    return UnitTestResult.Fail("Gameplay packet was not blocked for the transferring client");
                if (SaveFileTransferManager.BlocksOutbound(other, gameplay))
                    return UnitTestResult.Fail("Gameplay packet was blocked for an unrelated client");
                if (SaveFileTransferManager.BlocksOutbound(transferring, new SecureTransferPacket()))
                    return UnitTestResult.Fail("SecureTransferPacket was blocked during transfer");
                if (SaveFileTransferManager.BlocksOutbound(transferring, new SaveFileChunkPacket()))
                    return UnitTestResult.Fail("SaveFileChunkPacket was blocked during transfer");
                if (SaveFileTransferManager.BlocksOutbound(transferring, new TcpTransferStartPacket()))
                    return UnitTestResult.Fail("TcpTransferStartPacket was blocked during transfer");

                SaveFileTransferManager.EndTransfer(transferring);
                if (SaveFileTransferManager.IsTransferActive(transferring))
                    return UnitTestResult.Fail("EndTransfer did not clear the transferring client");
                if (SaveFileTransferManager.BlocksOutbound(transferring, gameplay))
                    return UnitTestResult.Fail("Gameplay packet remained blocked after transfer ended");

                return UnitTestResult.Pass("Transfer gate blocks gameplay traffic only for the transferring client and allows transfer packets");
            }
            finally
            {
                SaveFileTransferManager.CancelTransfersForClient(transferring);
            }
        }
    }
}
