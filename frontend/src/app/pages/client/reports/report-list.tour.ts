import type { TourDefinition } from '@/app/model/tour';
import { paginationTourSteps } from '@shared/components/pagination/pagination.tour';

export function reportListTour(): TourDefinition {
  return {
    id: 'relatorios',
    label: 'Sobre esta página',
    steps: [
      {
        id: 'abas',
        target: 'relatorios-abas',
        side: 'bottom',
        title: 'Duas formas de encontrar um relatório',
        text: '"Todos os relatórios" lista cada relatório publicado. "Orçamentos com relatório" agrupa os relatórios pelo orçamento que os gerou.',
      },
      {
        id: 'busca',
        target: 'relatorios-busca',
        side: 'bottom',
        title: 'Buscar um relatório',
        text: 'Procure pelo número do relatório, da solicitação ou do orçamento.',
      },
      {
        id: 'laboratorio',
        target: 'relatorios-laboratorio',
        side: 'bottom',
        title: 'Filtrar por laboratório',
        text: 'Escolha um laboratório para ver só os relatórios emitidos por ele. "Todos" volta à lista completa.',
      },
      {
        id: 'tabela',
        target: 'relatorios-tabela',
        side: 'top',
        title: 'Relatórios publicados',
        text: 'Cada linha é um relatório, com solicitação, amostra, laboratório, situação e data de publicação. O botão de olho abre o relatório em tela cheia, e o de download baixa o arquivo.',
      },
      {
        id: 'orcamentos-busca',
        target: 'relatorios-orcamentos-busca',
        side: 'bottom',
        title: 'Buscar um orçamento',
        text: 'Procure pelo ID da proposta, pelo nome ou pela empresa.',
      },
      {
        id: 'orcamento-cartao',
        target: 'relatorios-orcamento-cartao',
        title: 'Orçamento com relatório',
        text: 'Aqui aparecem apenas os orçamentos que já têm relatório publicado, com a etiqueta da etapa em que cada um está.',
      },
      {
        id: 'ver',
        target: 'relatorios-ver',
        side: 'left',
        title: 'Ver relatórios',
        text: 'Abre os relatórios deste orçamento, junto com o progresso da solicitação e o resumo da análise.',
      },
      ...paginationTourSteps(),
    ],
  };
}
