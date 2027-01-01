using TomasAI.IFM.Application.Backtesting.CaseResources;
public sealed class NatsControlFrameTests
{
 [Theory][InlineData("MSG _INBOX.test 1 42")][InlineData("MSG _INBOX.test 1 reply.token 42")]
 public void Actual_reply_frames_accept_optional_reply_subject(string line)=>Assert.Equal(42,CaseOwnedResourceBackend.ControlMessageBytes(line,"_INBOX.test"));
 [Theory][InlineData("MSG foreign 1 42")][InlineData("MSG _INBOX.test 2 42")][InlineData("MSG _INBOX.test 1 65537")][InlineData("MSG _INBOX.test 1 -1")][InlineData("HMSG _INBOX.test 1 10 42")]
 public void Foreign_subject_or_subscription_and_unbounded_payload_do_not_parse_as_reload_ack(string line)
  =>Assert.Throws<InvalidDataException>(()=>CaseOwnedResourceBackend.ControlMessageBytes(line,"_INBOX.test"));
}
