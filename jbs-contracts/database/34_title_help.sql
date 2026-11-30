-- Audit, 30 Nov 2026: the Title field's built-in example ("Freight services 2026") contradicted the suggested pattern (D-131).
-- Only changed where an admin hasn't reworded it.
UPDATE contracts.FieldDefinition
SET Help = N'For example Acme Casings_Supply Agreement_Collagen Casing: supplier, agreement type and what it covers.'
WHERE [Key] = N'title' AND IsBuiltIn = 1 AND Help = N'For example "Freight services 2026".';
