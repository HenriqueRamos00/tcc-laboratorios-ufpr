-- Histórico de monitoramento de óleo isolante para cinco equipamentos de demonstração.
-- Os equipamentos pertencem às empresas da cliente Mariana (Distribuidora e Geradora) e cada um
-- recebe de 4 a 6 ensaios (cromatografia e físico-química) distribuídos em campanhas semestrais.
-- Os relatórios ficam pendentes aqui; o runner valida, publica e ajusta as datas de publicação
-- para a data de cada campanha, de modo que as séries do portal mostrem a evolução no tempo.
--
-- Cenários:
--   DEMO-TR-CIC-01  transformador saudável, gases e óleo estáveis em três campanhas (6 ensaios)
--   DEMO-TR-PIN-02  falha térmica evoluindo de normal para não conforme, com recoleta (6 ensaios)
--   DEMO-RT-UMB-01  reator com entrada de umidade no óleo na última campanha (4 ensaios)
--   DEMO-TR-ELV-01  transformador elevador com degradação da celulose (CO/CO2) (5 ensaios)
--   DEMO-TR-AUX-02  transformador auxiliar novo, tudo normal (4 ensaios)

INSERT INTO instrumentos_laboratoriais (numero_patrimonio, nome, certificado_calibracao, calibracao_valida_ate)
SELECT seed.patrimonio, seed.nome, seed.certificado, DATE '2027-10-25'
FROM (VALUES
    ('DEMO-INS-003', 'Titulador Karl Fischer coulométrico de demonstração', 'CERT-DEMO-2026-003'),
    ('DEMO-INS-004', 'Medidor de rigidez dielétrica de demonstração', 'CERT-DEMO-2026-004'),
    ('DEMO-INS-005', 'Tensiômetro interfacial de demonstração', 'CERT-DEMO-2026-005')
) AS seed(patrimonio, nome, certificado)
WHERE NOT EXISTS (
    SELECT 1 FROM instrumentos_laboratoriais i WHERE i.numero_patrimonio = seed.patrimonio
);

INSERT INTO equipamentos (
    numero_serie, tag, tipo, subestacao, tensao_primaria, fabricante, ano_fabricacao,
    potencia_mva, tipo_oleo, volume_oleo_litros, empresa_id, nivel_risco, ativo
)
SELECT seed.numero_serie, seed.tag, seed.tipo, seed.subestacao, seed.tensao, seed.fabricante,
       seed.ano, seed.potencia, seed.tipo_oleo, seed.volume, empresa.id, seed.nivel_risco, TRUE
FROM (VALUES
    ('98765432000198', 'DEMO-TR-CIC-01', 'TR-2012-41873', 'TRANSFORMADOR', 'SE Cidade Industrial',
     CAST(138.000 AS NUMERIC(9, 3)), 'Atlas Transformadores', 2012, CAST(40.000 AS NUMERIC(12, 3)), 'Mineral naftênico',
     CAST(18500.000 AS NUMERIC(12, 3)), 'SAUDAVEL'),
    ('98765432000198', 'DEMO-TR-PIN-02', 'TR-2004-17520', 'TRANSFORMADOR', 'SE Pinheirinho',
     69.000, 'Meridiano Eletromecânica', 2004, 25.000, 'Mineral naftênico', 14200.000, 'CRITICO'),
    ('98765432000198', 'DEMO-RT-UMB-01', 'RT-2015-08341', 'REATOR', 'SE Umbará',
     230.000, 'Horizonte Equipamentos Elétricos', 2015, 30.000, 'Mineral parafínico', 22000.000, 'ATENCAO'),
    ('87654321000198', 'DEMO-TR-ELV-01', 'TR-2009-30215', 'TRANSFORMADOR', 'Subestação elevadora - UHE Demonstração',
     13.800, 'Boreal Indústria Elétrica', 2009, 120.000, 'Mineral naftênico', 45000.000, 'ATENCAO'),
    ('87654321000198', 'DEMO-TR-AUX-02', 'TR-2021-55408', 'TRANSFORMADOR', 'Serviços auxiliares - UHE Demonstração',
     13.800, 'Atlas Transformadores', 2021, 5.000, 'Mineral naftênico', 3200.000, 'SAUDAVEL')
) AS seed(cnpj, tag, numero_serie, tipo, subestacao, tensao, fabricante, ano, potencia, tipo_oleo,
          volume, nivel_risco)
JOIN empresas empresa ON empresa.cnpj = seed.cnpj
WHERE NOT EXISTS (SELECT 1 FROM equipamentos existente WHERE existente.tag = seed.tag);

-- Uma proposta por campanha e empresa; a recoleta extraordinária do DEMO-TR-PIN-02 tem proposta própria.
INSERT INTO orcamentos (
    empresa_id, code, name, status, stage, description, laboratory_name, protocol, scope,
    external_contact_name, external_contact_email, total_price, created_date
)
SELECT empresa.id, seed.code, seed.name, 'Finished', 'Relatório publicado', seed.description,
       'Laboratório de Óleos e Combustíveis', seed.protocol, seed.scope,
       seed.contact_name, seed.contact_email, seed.total_price, seed.created_date
FROM (VALUES
    ('98765432000198', 'DEMO-MON-2025-001', 'Monitoramento de óleo isolante - campanha 2025/2',
     'Campanha semestral de monitoramento preditivo dos transformadores da distribuidora.',
     'L-DEMO-2025-M-001-X', 'Cromatografia de gases dissolvidos e análise físico-química de DEMO-TR-CIC-01 e DEMO-TR-PIN-02.',
     'Mariana Costa', 'demo.cliente.mariana@example.test', CAST(2200.00 AS NUMERIC(19, 2)),
     TIMESTAMP WITH TIME ZONE '2025-08-25 09:00:00-03:00'),
    ('87654321000198', 'DEMO-MON-2025-002', 'Monitoramento de óleo isolante - campanha 2025/2',
     'Campanha semestral de monitoramento preditivo dos transformadores da usina.',
     'L-DEMO-2025-M-002-X', 'Cromatografia de gases dissolvidos e análise físico-química de DEMO-TR-ELV-01.',
     'Bruno Pereira', 'demo.cliente.bruno@example.test', 1100.00,
     TIMESTAMP WITH TIME ZONE '2025-08-27 09:00:00-03:00'),
    ('98765432000198', 'DEMO-MON-2026-001', 'Monitoramento de óleo isolante - campanha 2026/1',
     'Campanha semestral de monitoramento preditivo dos equipamentos da distribuidora.',
     'L-DEMO-2026-M-001-X', 'Cromatografia de gases dissolvidos de DEMO-TR-CIC-01, DEMO-TR-PIN-02 e DEMO-RT-UMB-01; físico-química de DEMO-TR-CIC-01 e DEMO-RT-UMB-01.',
     'Mariana Costa', 'demo.cliente.mariana@example.test', 2680.00,
     TIMESTAMP WITH TIME ZONE '2026-02-23 09:00:00-03:00'),
    ('87654321000198', 'DEMO-MON-2026-002', 'Monitoramento de óleo isolante - campanha 2026/1',
     'Campanha semestral de monitoramento preditivo dos transformadores da usina.',
     'L-DEMO-2026-M-002-X', 'Cromatografia de gases dissolvidos de DEMO-TR-ELV-01 e DEMO-TR-AUX-02; físico-química de DEMO-TR-AUX-02.',
     'Bruno Pereira', 'demo.cliente.bruno@example.test', 1580.00,
     TIMESTAMP WITH TIME ZONE '2026-02-25 09:00:00-03:00'),
    ('98765432000198', 'DEMO-MON-2026-003', 'Recoleta extraordinária - DEMO-TR-PIN-02',
     'Nova coleta para acompanhar a taxa de evolução dos gases de falha térmica do DEMO-TR-PIN-02.',
     'L-DEMO-2026-M-003-X', 'Cromatografia de gases dissolvidos de DEMO-TR-PIN-02.',
     'Mariana Costa', 'demo.cliente.mariana@example.test', 480.00,
     TIMESTAMP WITH TIME ZONE '2026-05-25 09:00:00-03:00'),
    ('98765432000198', 'DEMO-MON-2026-004', 'Monitoramento de óleo isolante - campanha 2026/2',
     'Campanha semestral de monitoramento preditivo dos equipamentos da distribuidora.',
     'L-DEMO-2026-M-004-X', 'Cromatografia de gases dissolvidos e análise físico-química de DEMO-TR-CIC-01, DEMO-TR-PIN-02 e DEMO-RT-UMB-01.',
     'Mariana Costa', 'demo.cliente.mariana@example.test', 3300.00,
     TIMESTAMP WITH TIME ZONE '2026-08-24 09:00:00-03:00'),
    ('87654321000198', 'DEMO-MON-2026-005', 'Monitoramento de óleo isolante - campanha 2026/2',
     'Campanha semestral de monitoramento preditivo dos transformadores da usina.',
     'L-DEMO-2026-M-005-X', 'Cromatografia de gases dissolvidos e análise físico-química de DEMO-TR-ELV-01 e DEMO-TR-AUX-02.',
     'Bruno Pereira', 'demo.cliente.bruno@example.test', 2200.00,
     TIMESTAMP WITH TIME ZONE '2026-08-26 09:00:00-03:00')
) AS seed(cnpj, code, name, description, protocol, scope, contact_name, contact_email,
          total_price, created_date)
JOIN empresas empresa ON empresa.cnpj = seed.cnpj
WHERE NOT EXISTS (SELECT 1 FROM orcamentos existente WHERE existente.code = seed.code);

-- Itens com a quantidade de amostras de cada análise; a soma fecha o total da proposta.
INSERT INTO itens_orcamento (orcamento_id, position, test_type, sample_count, standard, unit_price)
SELECT o.id, seed.position, seed.test_type, seed.sample_count, seed.standard, seed.unit_price
FROM (VALUES
    ('DEMO-MON-2025-001', 1, 'Cromatografia de gases dissolvidos', 2, 'ABNT NBR 7070', CAST(480.00 AS NUMERIC(19, 2))),
    ('DEMO-MON-2025-001', 2, 'Análise físico-química de óleo isolante', 2, 'ABNT NBR 10576', 620.00),
    ('DEMO-MON-2025-002', 1, 'Cromatografia de gases dissolvidos', 1, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2025-002', 2, 'Análise físico-química de óleo isolante', 1, 'ABNT NBR 10576', 620.00),
    ('DEMO-MON-2026-001', 1, 'Cromatografia de gases dissolvidos', 3, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2026-001', 2, 'Análise físico-química de óleo isolante', 2, 'ABNT NBR 10576', 620.00),
    ('DEMO-MON-2026-002', 1, 'Cromatografia de gases dissolvidos', 2, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2026-002', 2, 'Análise físico-química de óleo isolante', 1, 'ABNT NBR 10576', 620.00),
    ('DEMO-MON-2026-003', 1, 'Cromatografia de gases dissolvidos', 1, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2026-004', 1, 'Cromatografia de gases dissolvidos', 3, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2026-004', 2, 'Análise físico-química de óleo isolante', 3, 'ABNT NBR 10576', 620.00),
    ('DEMO-MON-2026-005', 1, 'Cromatografia de gases dissolvidos', 2, 'ABNT NBR 7070', 480.00),
    ('DEMO-MON-2026-005', 2, 'Análise físico-química de óleo isolante', 2, 'ABNT NBR 10576', 620.00)
) AS seed(code, position, test_type, sample_count, standard, unit_price)
JOIN orcamentos o ON o.code = seed.code
WHERE NOT EXISTS (
    SELECT 1 FROM itens_orcamento existente
    WHERE existente.orcamento_id = o.id AND existente.position = seed.position
);

-- Uma amostra de óleo por equipamento e campanha, vinculada ao equipamento analisado.
INSERT INTO amostras (codigo, descricao, orcamento_id, equipamento_analisado_id)
SELECT seed.codigo, seed.descricao, o.id, equipamento.id
FROM (VALUES
    ('A-MON-2025.2-TR-CIC-01', 'Óleo isolante - DEMO-TR-CIC-01 - campanha 2025/2', 'DEMO-MON-2025-001', 'DEMO-TR-CIC-01'),
    ('A-MON-2025.2-TR-PIN-02', 'Óleo isolante - DEMO-TR-PIN-02 - campanha 2025/2', 'DEMO-MON-2025-001', 'DEMO-TR-PIN-02'),
    ('A-MON-2025.2-TR-ELV-01', 'Óleo isolante - DEMO-TR-ELV-01 - campanha 2025/2', 'DEMO-MON-2025-002', 'DEMO-TR-ELV-01'),
    ('A-MON-2026.1-TR-CIC-01', 'Óleo isolante - DEMO-TR-CIC-01 - campanha 2026/1', 'DEMO-MON-2026-001', 'DEMO-TR-CIC-01'),
    ('A-MON-2026.1-TR-PIN-02', 'Óleo isolante - DEMO-TR-PIN-02 - campanha 2026/1', 'DEMO-MON-2026-001', 'DEMO-TR-PIN-02'),
    ('A-MON-2026.1-RT-UMB-01', 'Óleo isolante - DEMO-RT-UMB-01 - campanha 2026/1', 'DEMO-MON-2026-001', 'DEMO-RT-UMB-01'),
    ('A-MON-2026.1-TR-ELV-01', 'Óleo isolante - DEMO-TR-ELV-01 - campanha 2026/1', 'DEMO-MON-2026-002', 'DEMO-TR-ELV-01'),
    ('A-MON-2026.1-TR-AUX-02', 'Óleo isolante - DEMO-TR-AUX-02 - campanha 2026/1', 'DEMO-MON-2026-002', 'DEMO-TR-AUX-02'),
    ('A-MON-2026.R-TR-PIN-02', 'Óleo isolante - DEMO-TR-PIN-02 - recoleta extraordinária', 'DEMO-MON-2026-003', 'DEMO-TR-PIN-02'),
    ('A-MON-2026.2-TR-CIC-01', 'Óleo isolante - DEMO-TR-CIC-01 - campanha 2026/2', 'DEMO-MON-2026-004', 'DEMO-TR-CIC-01'),
    ('A-MON-2026.2-TR-PIN-02', 'Óleo isolante - DEMO-TR-PIN-02 - campanha 2026/2', 'DEMO-MON-2026-004', 'DEMO-TR-PIN-02'),
    ('A-MON-2026.2-RT-UMB-01', 'Óleo isolante - DEMO-RT-UMB-01 - campanha 2026/2', 'DEMO-MON-2026-004', 'DEMO-RT-UMB-01'),
    ('A-MON-2026.2-TR-ELV-01', 'Óleo isolante - DEMO-TR-ELV-01 - campanha 2026/2', 'DEMO-MON-2026-005', 'DEMO-TR-ELV-01'),
    ('A-MON-2026.2-TR-AUX-02', 'Óleo isolante - DEMO-TR-AUX-02 - campanha 2026/2', 'DEMO-MON-2026-005', 'DEMO-TR-AUX-02')
) AS seed(codigo, descricao, quote_code, tag)
JOIN orcamentos o ON o.code = seed.quote_code
JOIN equipamentos equipamento ON equipamento.tag = seed.tag
WHERE NOT EXISTS (SELECT 1 FROM amostras existente WHERE existente.codigo = seed.codigo);

-- Ensaios já marcados como publicados; published_at é a data que o runner aplica ao relatório.
-- Cromatografia fica com a técnica Helena e físico-química com a técnica Camila.
INSERT INTO execucoes_ensaios (
    codigo, amostra_id, orcamento_id, responsavel_id, tipo, tipo_analise, metodo, norma,
    data_agendada, classificacao_analise, texto_laudo, status, report_reference, published_at,
    version, atualizado_em
)
SELECT seed.codigo_temp, a.id, a.orcamento_id, tecnico.id,
       CASE seed.tipo_analise WHEN 'chromatography' THEN 'Cromatografia de gases dissolvidos'
            ELSE 'Análise físico-química de óleo isolante' END,
       seed.tipo_analise,
       CASE seed.tipo_analise WHEN 'chromatography' THEN 'Cromatografia gasosa'
            ELSE 'Análise físico-química' END,
       CASE seed.tipo_analise WHEN 'chromatography' THEN 'ABNT NBR 7070'
            ELSE 'ABNT NBR 10576' END,
       seed.data_agendada, seed.classificacao, seed.texto, 'report-published',
       REPLACE(seed.sample_code, 'A-MON-', 'LAUDO-MON-')
           || CASE seed.tipo_analise WHEN 'chromatography' THEN '-CG' ELSE '-FQ' END,
       seed.published_at, 0, seed.published_at
FROM (VALUES
    -- DEMO-TR-CIC-01: transformador saudável.
    ('EQP-TMP-01', 'A-MON-2025.2-TR-CIC-01', 'chromatography', DATE '2025-09-10', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-22 10:00:00-03:00',
     'Concentrações de gases dissolvidos dentro dos valores típicos para transformadores em operação. Sem indícios de falha incipiente. Manter a periodicidade semestral de coleta.'),
    ('EQP-TMP-02', 'A-MON-2025.2-TR-CIC-01', 'physical-chemical', DATE '2025-09-10', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-23 15:00:00-03:00',
     'Óleo isolante com características físico-químicas adequadas ao uso, conforme ABNT NBR 10576. Manter monitoramento de rotina.'),
    ('EQP-TMP-03', 'A-MON-2026.1-TR-CIC-01', 'chromatography', DATE '2026-03-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-23 10:00:00-03:00',
     'Leve incremento de CO e CO2 compatível com o envelhecimento natural do papel isolante. Demais gases estáveis. Condição normal.'),
    ('EQP-TMP-04', 'A-MON-2026.1-TR-CIC-01', 'physical-chemical', DATE '2026-03-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-24 15:00:00-03:00',
     'Parâmetros físico-químicos estáveis em relação à campanha anterior. Óleo adequado ao uso.'),
    ('EQP-TMP-05', 'A-MON-2026.2-TR-CIC-01', 'chromatography', DATE '2026-09-09', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-21 10:00:00-03:00',
     'Perfil de gases estável ao longo das três últimas campanhas. Nenhuma ação corretiva necessária.'),
    ('EQP-TMP-06', 'A-MON-2026.2-TR-CIC-01', 'physical-chemical', DATE '2026-09-09', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-22 15:00:00-03:00',
     'Resultados dentro dos limites da ABNT NBR 10576 para óleo em uso. Manter a periodicidade semestral.'),
    -- DEMO-TR-PIN-02: falha térmica em evolução.
    ('EQP-TMP-07', 'A-MON-2025.2-TR-PIN-02', 'chromatography', DATE '2025-09-10', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-22 10:30:00-03:00',
     'Gases dissolvidos dentro dos valores típicos para a idade do equipamento. Sem indícios de falha.'),
    ('EQP-TMP-08', 'A-MON-2025.2-TR-PIN-02', 'physical-chemical', DATE '2025-09-10', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-23 15:30:00-03:00',
     'Óleo isolante em condição adequada de uso.'),
    ('EQP-TMP-09', 'A-MON-2026.1-TR-PIN-02', 'chromatography', DATE '2026-03-11', 'alerta',
     TIMESTAMP WITH TIME ZONE '2026-03-23 10:30:00-03:00',
     'Aumento significativo de metano e etileno em relação à campanha anterior. O Triângulo de Duval indica falha térmica entre 300 °C e 700 °C (T2). Recomenda-se nova coleta em até 90 dias para avaliar a taxa de evolução.'),
    ('EQP-TMP-10', 'A-MON-2026.R-TR-PIN-02', 'chromatography', DATE '2026-06-03', 'alerta',
     TIMESTAMP WITH TIME ZONE '2026-06-10 11:00:00-03:00',
     'A recoleta extraordinária confirma a evolução dos gases característicos de falha térmica, com etileno em crescimento e traços de acetileno. Recomenda-se inspeção termográfica e redução de carregamento até a próxima análise.'),
    ('EQP-TMP-11', 'A-MON-2026.2-TR-PIN-02', 'chromatography', DATE '2026-09-09', 'nao-conforme',
     TIMESTAMP WITH TIME ZONE '2026-09-21 10:30:00-03:00',
     'O etileno passou a predominar sobre o metano, com hidrogênio e acetileno em elevação. Diagnóstico de falha térmica acima de 700 °C (T3), com risco de evolução para falha elétrica. Recomenda-se retirada programada de serviço para inspeção interna.'),
    ('EQP-TMP-12', 'A-MON-2026.2-TR-PIN-02', 'physical-chemical', DATE '2026-09-09', 'alerta',
     TIMESTAMP WITH TIME ZONE '2026-09-22 15:30:00-03:00',
     'Teor de água, índice de neutralização e fator de potência em elevação, com tensão interfacial próxima ao limite. Há indícios de degradação do óleo associada à falha térmica. Recomenda-se tratamento ou regeneração do óleo após a inspeção.'),
    -- DEMO-RT-UMB-01: reator com entrada de umidade.
    ('EQP-TMP-13', 'A-MON-2026.1-RT-UMB-01', 'chromatography', DATE '2026-03-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-23 11:00:00-03:00',
     'Concentrações de gases dissolvidos compatíveis com a operação normal do reator.'),
    ('EQP-TMP-14', 'A-MON-2026.1-RT-UMB-01', 'physical-chemical', DATE '2026-03-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-24 16:00:00-03:00',
     'Características físico-químicas adequadas ao uso.'),
    ('EQP-TMP-15', 'A-MON-2026.2-RT-UMB-01', 'chromatography', DATE '2026-09-09', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-21 11:00:00-03:00',
     'Perfil de gases estável em relação à campanha anterior. Condição normal.'),
    ('EQP-TMP-16', 'A-MON-2026.2-RT-UMB-01', 'physical-chemical', DATE '2026-09-09', 'alerta',
     TIMESTAMP WITH TIME ZONE '2026-09-22 16:00:00-03:00',
     'Teor de água próximo ao limite de 40 ppm e redução da rigidez dielétrica. Possível entrada de umidade pelo sistema de preservação do óleo. Recomenda-se verificar a sílica-gel e as vedações e repetir a análise em 90 dias.'),
    -- DEMO-TR-ELV-01: degradação térmica da celulose.
    ('EQP-TMP-17', 'A-MON-2025.2-TR-ELV-01', 'chromatography', DATE '2025-09-12', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-24 10:00:00-03:00',
     'Gases dissolvidos dentro dos valores típicos para transformador elevador. CO e CO2 em níveis compatíveis com a idade do equipamento.'),
    ('EQP-TMP-18', 'A-MON-2025.2-TR-ELV-01', 'physical-chemical', DATE '2025-09-12', 'normal',
     TIMESTAMP WITH TIME ZONE '2025-09-25 15:00:00-03:00',
     'Óleo isolante com características adequadas ao uso.'),
    ('EQP-TMP-19', 'A-MON-2026.1-TR-ELV-01', 'chromatography', DATE '2026-03-13', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-25 10:00:00-03:00',
     'Crescimento moderado de CO e CO2; demais gases estáveis. Condição normal, com recomendação de acompanhar a evolução dos óxidos de carbono.'),
    ('EQP-TMP-20', 'A-MON-2026.2-TR-ELV-01', 'chromatography', DATE '2026-09-11', 'alerta',
     TIMESTAMP WITH TIME ZONE '2026-09-23 10:00:00-03:00',
     'Óxidos de carbono acima dos valores típicos e em crescimento, com relação CO2/CO indicando degradação térmica da celulose. Recomenda-se análise de compostos furânicos e revisão das condições de carregamento e refrigeração.'),
    ('EQP-TMP-21', 'A-MON-2026.2-TR-ELV-01', 'physical-chemical', DATE '2026-09-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-24 15:00:00-03:00',
     'Parâmetros físico-químicos dentro dos limites. Óleo adequado ao uso.'),
    -- DEMO-TR-AUX-02: transformador auxiliar novo.
    ('EQP-TMP-22', 'A-MON-2026.1-TR-AUX-02', 'chromatography', DATE '2026-03-13', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-25 10:30:00-03:00',
     'Baixas concentrações de gases dissolvidos, compatíveis com equipamento de pouco tempo de operação.'),
    ('EQP-TMP-23', 'A-MON-2026.1-TR-AUX-02', 'physical-chemical', DATE '2026-03-13', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-03-26 15:00:00-03:00',
     'Óleo isolante em excelente condição.'),
    ('EQP-TMP-24', 'A-MON-2026.2-TR-AUX-02', 'chromatography', DATE '2026-09-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-23 10:30:00-03:00',
     'Perfil de gases estável. Condição normal.'),
    ('EQP-TMP-25', 'A-MON-2026.2-TR-AUX-02', 'physical-chemical', DATE '2026-09-11', 'normal',
     TIMESTAMP WITH TIME ZONE '2026-09-24 15:30:00-03:00',
     'Resultados dentro dos limites. Manter a periodicidade de coleta.')
) AS seed(codigo_temp, sample_code, tipo_analise, data_agendada, classificacao, published_at, texto)
JOIN amostras a ON a.codigo = seed.sample_code
JOIN usuarios tecnico
  ON tecnico.email_normalizado = CASE seed.tipo_analise
         WHEN 'chromatography' THEN 'demo.tecnico.helena@example.test'
         ELSE 'demo.tecnico.camila@example.test' END
 AND tecnico.perfil = 'TECNICO'
WHERE NOT EXISTS (
    SELECT 1 FROM execucoes_ensaios existente
    WHERE existente.amostra_id = a.id AND existente.tipo_analise = seed.tipo_analise
);

INSERT INTO execucoes_instrumentos (execucao_id, instrumento_id)
SELECT e.id, i.id
FROM execucoes_ensaios e
JOIN amostras a ON a.id = e.amostra_id
JOIN instrumentos_laboratoriais i
  ON (e.tipo_analise = 'chromatography' AND i.numero_patrimonio = 'DEMO-INS-001')
  OR (e.tipo_analise = 'physical-chemical'
      AND i.numero_patrimonio IN ('DEMO-INS-003', 'DEMO-INS-004', 'DEMO-INS-005'))
WHERE a.codigo LIKE 'A-MON-%'
  AND NOT EXISTS (
      SELECT 1 FROM execucoes_instrumentos existente
      WHERE existente.execucao_id = e.id AND existente.instrumento_id = i.id
  );

-- Cromatografia (ppm). NULL significa gás não detectado.
INSERT INTO medicoes_ensaios (
    execucao_id, codigo, nome, posicao, unidade, metodo, limite_referencia,
    tipo_resultado, quantidade, resultado_textual
)
SELECT medida.execucao_id, medida.codigo, medida.nome, medida.posicao, 'ppm', 'ABNT NBR 7070', NULL,
       CASE WHEN medida.valor IS NULL THEN 'not-detected' ELSE 'quantity' END, medida.valor, NULL
FROM (
    SELECT e.id AS execucao_id, gas.codigo, gas.nome, gas.posicao,
           CASE gas.codigo
               WHEN 'h2' THEN leitura.h2 WHEN 'o2' THEN leitura.o2 WHEN 'n2' THEN leitura.n2
               WHEN 'ch4' THEN leitura.ch4 WHEN 'co' THEN leitura.co WHEN 'co2' THEN leitura.co2
               WHEN 'c2h4' THEN leitura.c2h4 WHEN 'c2h6' THEN leitura.c2h6 WHEN 'c2h2' THEN leitura.c2h2
           END AS valor
    FROM (VALUES
        ('A-MON-2025.2-TR-CIC-01', CAST(18 AS NUMERIC(24, 8)), CAST(18200 AS NUMERIC(24, 8)), CAST(52400 AS NUMERIC(24, 8)),
         CAST(9 AS NUMERIC(24, 8)), CAST(142 AS NUMERIC(24, 8)), CAST(1180 AS NUMERIC(24, 8)),
         CAST(4 AS NUMERIC(24, 8)), CAST(6 AS NUMERIC(24, 8)), CAST(NULL AS NUMERIC(24, 8))),
        ('A-MON-2026.1-TR-CIC-01', 21, 17650, 53100, 11, 158, 1265, 5, 7, NULL),
        ('A-MON-2026.2-TR-CIC-01', 23, 17300, 53800, 12, 171, 1340, 5, 8, NULL),
        ('A-MON-2025.2-TR-PIN-02', 35, 16800, 55200, 28, 265, 2050, 14, 19, NULL),
        ('A-MON-2026.1-TR-PIN-02', 88, 15900, 56100, 142, 318, 2380, 96, 58, 0.6),
        ('A-MON-2026.R-TR-PIN-02', 124, 15200, 56800, 205, 332, 2470, 168, 71, 1.4),
        ('A-MON-2026.2-TR-PIN-02', 312, 14600, 57300, 286, 351, 2610, 318, 82, 9.5),
        ('A-MON-2026.1-RT-UMB-01', 26, 19800, 54100, 14, 205, 1620, 6, 9, NULL),
        ('A-MON-2026.2-RT-UMB-01', 31, 21400, 55900, 16, 228, 1790, 7, 10, NULL),
        ('A-MON-2025.2-TR-ELV-01', 42, 9800, 61200, 31, 298, 2900, 12, 22, NULL),
        ('A-MON-2026.1-TR-ELV-01', 51, 9400, 61900, 38, 376, 3420, 15, 26, NULL),
        ('A-MON-2026.2-TR-ELV-01', 63, 9100, 62400, 44, 568, 5240, 17, 29, NULL),
        ('A-MON-2026.1-TR-AUX-02', 8, 20500, 51800, 3, 64, 520, 1, 2, NULL),
        ('A-MON-2026.2-TR-AUX-02', 10, 20100, 52300, 4, 79, 610, 1, 2, NULL)
    ) AS leitura(sample_code, h2, o2, n2, ch4, co, co2, c2h4, c2h6, c2h2)
    CROSS JOIN (VALUES
        ('h2', 'Hidrogênio', 0), ('o2', 'Oxigênio', 1), ('n2', 'Nitrogênio', 2),
        ('ch4', 'Metano', 3), ('co', 'Monóxido de Carbono', 4), ('co2', 'Dióxido de Carbono', 5),
        ('c2h4', 'Etileno', 6), ('c2h6', 'Etano', 7), ('c2h2', 'Acetileno', 8)
    ) AS gas(codigo, nome, posicao)
    JOIN amostras a ON a.codigo = leitura.sample_code
    JOIN execucoes_ensaios e ON e.amostra_id = a.id AND e.tipo_analise = 'chromatography'
) medida
WHERE NOT EXISTS (
    SELECT 1 FROM medicoes_ensaios existente
    WHERE existente.execucao_id = medida.execucao_id AND existente.codigo = medida.codigo
);

-- Totalizadores calculados a partir dos gases acima, para fecharem com a soma conferida pelo portal.
INSERT INTO medicoes_ensaios (
    execucao_id, codigo, nome, posicao, unidade, metodo, limite_referencia,
    tipo_resultado, quantidade, resultado_textual
)
SELECT e.id, total.codigo, total.nome, total.posicao, 'ppm', 'ABNT NBR 7070', NULL,
       'quantity', SUM(m.quantidade), NULL
FROM execucoes_ensaios e
JOIN amostras a ON a.id = e.amostra_id
CROSS JOIN (VALUES
    ('combustible-gases', 'Total de Gases Combustíveis', 9),
    ('total-gases', 'Total de Gases', 10)
) AS total(codigo, nome, posicao)
JOIN medicoes_ensaios m
  ON m.execucao_id = e.id
 AND m.tipo_resultado = 'quantity'
 AND m.codigo IN ('h2', 'o2', 'n2', 'ch4', 'co', 'co2', 'c2h4', 'c2h6', 'c2h2')
 AND (total.codigo = 'total-gases' OR m.codigo IN ('h2', 'ch4', 'co', 'c2h4', 'c2h6', 'c2h2'))
WHERE a.codigo LIKE 'A-MON-%'
  AND e.tipo_analise = 'chromatography'
  AND NOT EXISTS (
      SELECT 1 FROM medicoes_ensaios existente
      WHERE existente.execucao_id = e.id AND existente.codigo = total.codigo
  )
GROUP BY e.id, total.codigo, total.nome, total.posicao;

-- Físico-química com método e limite da ABNT NBR 10576 para óleo mineral em uso.
INSERT INTO medicoes_ensaios (
    execucao_id, codigo, nome, posicao, unidade, metodo, limite_referencia,
    tipo_resultado, quantidade, resultado_textual
)
SELECT medida.execucao_id, medida.codigo, medida.nome, medida.posicao, medida.unidade,
       medida.metodo, medida.limite, 'quantity', medida.valor, NULL
FROM (
    SELECT e.id AS execucao_id, item.codigo, item.nome, item.posicao, item.unidade,
           item.metodo, item.limite,
           CASE item.codigo
               WHEN 'neutralization-index' THEN leitura.neutralizacao
               WHEN 'water-content' THEN leitura.agua
               WHEN 'density' THEN leitura.densidade
               WHEN 'power-factor-100c' THEN leitura.fator_potencia
               WHEN 'dielectric-strength' THEN leitura.rigidez
               WHEN 'interfacial-tension' THEN leitura.tensao_interfacial
           END AS valor
    FROM (VALUES
        ('A-MON-2025.2-TR-CIC-01', CAST(0.03 AS NUMERIC(24, 8)), CAST(12 AS NUMERIC(24, 8)),
         CAST(0.878 AS NUMERIC(24, 8)), CAST(2.1 AS NUMERIC(24, 8)), CAST(72 AS NUMERIC(24, 8)),
         CAST(38 AS NUMERIC(24, 8))),
        ('A-MON-2026.1-TR-CIC-01', 0.03, 14, 0.878, 2.4, 70, 37),
        ('A-MON-2026.2-TR-CIC-01', 0.04, 13, 0.879, 2.6, 71, 36),
        ('A-MON-2025.2-TR-PIN-02', 0.06, 18, 0.884, 4.8, 64, 31),
        ('A-MON-2026.2-TR-PIN-02', 0.14, 34, 0.885, 11.5, 46, 22),
        ('A-MON-2026.1-RT-UMB-01', 0.05, 19, 0.881, 3.9, 61, 30),
        ('A-MON-2026.2-RT-UMB-01', 0.08, 37, 0.881, 7.2, 43, 27),
        ('A-MON-2025.2-TR-ELV-01', 0.04, 9, 0.872, 2.8, 74, 35),
        ('A-MON-2026.2-TR-ELV-01', 0.07, 15, 0.873, 4.1, 68, 32),
        ('A-MON-2026.1-TR-AUX-02', 0.01, 7, 0.869, 0.9, 78, 42),
        ('A-MON-2026.2-TR-AUX-02', 0.02, 8, 0.869, 1.1, 77, 41)
    ) AS leitura(sample_code, neutralizacao, agua, densidade, fator_potencia, rigidez, tensao_interfacial)
    CROSS JOIN (VALUES
        ('neutralization-index', 'Índice de Neutralização', 0, 'mg KOH/g', 'ABNT NBR 14248', 'máx. 0,20'),
        ('water-content', 'Teor de Água', 1, 'ppm', 'ABNT NBR 10710', 'máx. 40'),
        ('density', 'Densidade a 20/4°C', 2, 'g/mL', 'ABNT NBR 14065', '-'),
        ('power-factor-100c', 'Fator de Potência a 100°C', 3, '%', 'ABNT NBR 12133', 'máx. 20'),
        ('dielectric-strength', 'Rigidez Dielétrica', 4, 'kV', 'ABNT NBR IEC 60156', 'min. 40'),
        ('interfacial-tension', 'Tensão Interfacial', 5, 'dina/cm', 'ABNT NBR 6234', 'min. 20')
    ) AS item(codigo, nome, posicao, unidade, metodo, limite)
    JOIN amostras a ON a.codigo = leitura.sample_code
    JOIN execucoes_ensaios e ON e.amostra_id = a.id AND e.tipo_analise = 'physical-chemical'
) medida
WHERE NOT EXISTS (
    SELECT 1 FROM medicoes_ensaios existente
    WHERE existente.execucao_id = medida.execucao_id AND existente.codigo = medida.codigo
);

-- Código definitivo no mesmo formato do cadastro pela aplicação: E-{id}/{ano}.
UPDATE execucoes_ensaios
SET codigo = 'E-' || id || '/' || CAST(EXTRACT(YEAR FROM data_agendada) AS INTEGER)
WHERE codigo LIKE 'EQP-TMP-%';

-- Relatórios pendentes; o runner valida e publica cada um pelos casos de uso da aplicação.
INSERT INTO relatorios_tecnicos (
    execucao_id, validation_status, created_at, published, published_at, version
)
SELECT e.id, 'PENDING_VALIDATION', CURRENT_TIMESTAMP, FALSE, NULL, 0
FROM execucoes_ensaios e
JOIN amostras a ON a.id = e.amostra_id
WHERE a.codigo LIKE 'A-MON-%'
  AND e.status = 'report-published'
  AND NOT EXISTS (SELECT 1 FROM relatorios_tecnicos r WHERE r.execucao_id = e.id);
