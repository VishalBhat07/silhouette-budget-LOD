import unittest

from analyze_locked_allocation import Decision, match_spend, paired_quality


class LockedAllocationTests(unittest.TestCase):
    def test_two_percent_uses_larger_spend_and_includes_boundary(self):
        self.assertTrue(match_spend(980, 1000))
        self.assertTrue(match_spend(1000, 980))
        self.assertFalse(match_spend(979, 1000))

    def test_compares_only_paired_frames_at_comparable_spend(self):
        def decision(spend, error):
            result = Decision(spend, True)
            result.errors.append(error)
            return result

        baseline = {
            0: decision(980, .2),
            1: decision(1000, .1),
            2: decision(979, .5),
        }
        candidate = {
            0: decision(1000, .1),
            1: decision(1000, .15),
            2: decision(1000, .02),
        }
        result = paired_quality(baseline, candidate)
        self.assertEqual((result["matched"], result["poses"]), (2, 3))
        self.assertEqual((result["wins"], result["losses"], result["ties"]), (1, 1, 0))
        self.assertAlmostEqual(result["gain_pp"], 2.5)


if __name__ == "__main__":
    unittest.main()
