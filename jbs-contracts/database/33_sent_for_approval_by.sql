-- Security review, 30 Nov 2026: the person who sends a contract or Variation for approval can't approve it (old rule A-07,
-- "the submitter is not the approver"), even when they hold both the Contract owner and Approver ticks.
ALTER TABLE contracts.Contract ADD SentForApprovalById INT NULL CONSTRAINT FK_Contract_SentForApprovalBy REFERENCES contracts.Person(Id);
ALTER TABLE contracts.Variation ADD SentForApprovalById INT NULL CONSTRAINT FK_Variation_SentForApprovalBy REFERENCES contracts.Person(Id);
