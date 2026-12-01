import type { TourDefinition } from '@/app/model/tour';
import { paginationTourSteps } from '@shared/components/pagination/pagination.tour';

export function equipmentListTour(): TourDefinition {
  return {
    id: 'equipamentos',
    label: 'Sobre esta página',
    steps: [
      {
        id: 'busca',
        target: 'equipamentos-busca',
        side: 'bottom',
        title: 'Buscar um equipamento',
        text: 'Procure pelo número de série ou pela TAG do equipamento.',
      },
      {
        id: 'situacao',
        target: 'equipamentos-situacao',
        side: 'bottom',
        title: 'Filtrar pela situação',
        text: 'Cada botão traz quantos equipamentos estão em cada situação, conforme a cor do resultado nos laudos assinados. Clique num botão para ver só os equipamentos dele e clique de novo para voltar à lista completa. As quantidades contam só os equipamentos com laudos já lidos.',
      },
      {
        id: 'tabela',
        target: 'equipamentos-tabela',
        side: 'top',
        title: 'Equipamentos da sua empresa',
        text: 'A lista traz número de série, TAG, tipo, quantos relatórios cada equipamento já tem e a situação pelos laudos assinados. Os equipamentos da página que ainda não tiveram os laudos lidos são atualizados sozinhos, e o botão Atualizar do título busca os laudos dos demais equipamentos da empresa.',
      },
      {
        id: 'detalhes',
        target: 'equipamentos-detalhes',
        side: 'left',
        title: 'Ver detalhes',
        text: 'Abre a ficha do equipamento, com os dados de identificação, o histórico de relatórios e o acesso aos indicadores de saúde.',
      },
      ...paginationTourSteps(),
    ],
  };
}
