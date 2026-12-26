"""Controlled ABI guards; no native invocation or financial readiness claim."""
import base64, copy, hashlib, importlib.util, struct, unittest, uuid
from pathlib import Path
spec=importlib.util.spec_from_file_location('review',Path(__file__).with_name('Review-SP16NativeMappingOffline.py'))
review=importlib.util.module_from_spec(spec);spec.loader.exec_module(review)

class PublicationGuards(unittest.TestCase):
    def setUp(self):
        raw=bytearray(656)
        struct.pack_into('<4I',raw,0,128,1,2,10252)
        struct.pack_into('<4I',raw,128,656,7,3,0)
        struct.pack_into('<q',raw,152,41)
        struct.pack_into('<q',raw,256,42)
        raw[320:336]=uuid.UUID('00112233-4455-6677-8899-aabbccddeeff').bytes_le
        struct.pack_into('<q',raw,336,1347)
        self.value=dict(Encoding='NativeLivePublication.ManagedAbi656.v1',Base64=base64.b64encode(raw).decode(),Sha256=hashlib.sha256(raw).hexdigest(),Kind=2,NativeTradeOrdinal=1347,NativeTradeStreamEpoch='00112233-4455-6677-8899-aabbccddeeff',TradeProviderSequence=42,QuoteProviderSequence=41)
    def test_layout_preserves_distinct_coordinates(self):
        v=review.decode_publication(self.value)
        self.assertEqual((1347,42,41,3),(v['NativeTradeOrdinal'],v['TradeProviderSequence'],v['QuoteProviderSequence'],v['Update']))
    def test_changed_or_hidden_metadata_rejected(self):
        for name,wrong in [('NativeTradeOrdinal',None),('NativeTradeOrdinal',1407),('NativeTradeStreamEpoch',str(uuid.UUID(int=0))),('TradeProviderSequence',1347),('QuoteProviderSequence',None),('Kind',1)]:
            with self.subTest(name=name,wrong=wrong):
                value=copy.deepcopy(self.value);value[name]=wrong
                with self.assertRaisesRegex(ValueError,'MetadataMustMatchAbiBytes'):review.decode_publication(value)
    def test_changed_original_bytes_rejected(self):
        value=copy.deepcopy(self.value);value['Base64']=base64.b64encode(bytes(656)).decode()
        with self.assertRaisesRegex(ValueError,'OriginalPublicationBytes'):review.decode_publication(value)
    def test_fractional_time_and_offset_preserved(self):
        self.assertEqual(100,review.instant_ns('1970-01-01T00:00:00.0000001Z'))
        self.assertEqual(100,review.instant_ns('1969-12-31T19:00:00.0000001-05:00'))
    def quote(self):
        value=copy.deepcopy(self.value);raw=bytearray(base64.b64decode(value['Base64']))
        struct.pack_into('<I',raw,8,1);struct.pack_into('<I',raw,136,1)
        struct.pack_into('<q',raw,184,1);struct.pack_into('<q',raw,216,1)
        value.update(Kind=1,Base64=base64.b64encode(raw).decode(),Sha256=hashlib.sha256(raw).hexdigest())
        return value
    def test_quote_with_cached_trade_is_not_a_new_trade(self):
        quote=self.quote()
        self.assertEqual('QuoteOnly',review.checkpoint_kind(dict(Presence=1,TradeSize=0),[quote]))
        self.assertEqual(1347,review.decode_publication(quote)['NativeTradeOrdinal'])
        with self.assertRaisesRegex(ValueError,'TradeCheckpoint'):review.checkpoint_kind(dict(Presence=3,TradeSize=1),[quote])
    def test_quote_cannot_hide_new_trade_or_nonzero_trade_size(self):
        for frame,pubs in [(dict(Presence=1,TradeSize=1),[self.quote()]),(dict(Presence=1,TradeSize=0),[self.quote(),self.value])]:
            with self.subTest(frame=frame,count=len(pubs)):
                with self.assertRaisesRegex(ValueError,'QuoteCheckpoint'):review.checkpoint_kind(frame,pubs)
if __name__=='__main__':unittest.main()
