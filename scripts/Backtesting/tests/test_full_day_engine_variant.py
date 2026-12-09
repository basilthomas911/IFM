import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

spec=importlib.util.spec_from_file_location('full_day',Path(__file__).resolve().parents[1]/'Build-GenuineFullDayEngineVariant.py')
tool=importlib.util.module_from_spec(spec);spec.loader.exec_module(tool)


class FullDayTests(unittest.TestCase):
    def test_only_engine_changes_and_no_overnight_or_calendar_reference_is_removed(self):
        with tempfile.TemporaryDirectory() as temporary:
            root=Path(temporary);source=root/'source.json';preset=root/'preset.json';engine=root/'engine.exe'
            document={'ValueDate':'2026-11-04','ReplayExecutable':{'Sha256':'old'},'MarketArchives':[{'Path':'untouched'}],
                'EconomicCalendar':{'Path':'original'},'AdditionalEconomicCalendars':[{'Path':'later'}],
                'InitialHistoryStartUtc':'2026-11-03T23:00:00Z','InitializationPublicationStartUtc':'2026-11-03T23:05:01Z',
                'BusinessStartUtc':'2026-11-03T23:05:02.5246056Z','BusinessExclusiveEndUtc':'2026-11-04T22:00:00Z'}
            source.write_text(json.dumps(document));preset.write_text('{}');engine.write_bytes(b'engine')
            with patch.object(tool,'ORIGINAL_SHA256',tool.reference(source)['Sha256']):
                proof=tool.build(source,engine,tool.reference(engine)['Sha256'],preset,root/'new')
                derived=json.loads(Path(proof['DerivedDataset']['Path']).read_bytes())
                derived['ReplayExecutable']=document['ReplayExecutable'];self.assertEqual(document,derived)
                self.assertFalse(proof['TradingAcceptanceQualified']);self.assertFalse(proof['Activated'])
                fragment=json.loads((root/'new'/'REVIEW-ONLY-catalog-fragment.json').read_bytes())
                self.assertEqual(proof['DerivedDataset']['Sha256'],fragment[0]['Choice']['SourceManifestSha256'])
                with self.assertRaises(FileExistsError):tool.build(source,engine,tool.reference(engine)['Sha256'],preset,root/'new')
                with self.assertRaises(ValueError):tool.build(source,engine,'f'*64,preset,root/'bad-engine')
                preset.write_text('{"QuoteProjection":{"PolicyVersion":"anything"}}')
                with self.assertRaises(ValueError):tool.build(source,engine,tool.reference(engine)['Sha256'],preset,root/'bad-preset')
            with self.assertRaises(ValueError):tool.build(source,engine,tool.reference(engine)['Sha256'],preset,root/'foreign-source')
